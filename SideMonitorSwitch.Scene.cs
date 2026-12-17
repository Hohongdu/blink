// 깜빡이 장면: 여러 동작을 한 번에 (V_1.7)
//   퇴근      = 지금 설정 저장 → 켜진 모니터 끄기(대기 04) → 음소거 → 최대 절전 모드
//   작업 시작 = 퇴근 때 켜져 있던 모니터 켜기 → 저장한 밝기 · 음량 · 음소거 · 출력 장치로 되돌리기
// 화면(UI)과 명령줄(scene 1 / scene 2)이 같은 코드를 쓴다. 모든 함수는 백그라운드 스레드에서 부른다.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading;
using System.Windows.Forms;

namespace SideMonitorSwitch
{
    // 퇴근 때 저장하는 설정. -1 = 그 값은 읽지 못해 되돌리지 않는다.
    public class SceneState
    {
        public string SavedAt = "";
        public Dictionary<int, int> Powers = new Dictionary<int, int>();    // 1 왼쪽, 2 오른쪽
        public Dictionary<int, int> Brights = new Dictionary<int, int>();   // 1 왼쪽, 2 오른쪽, 3 노트북
        public int Volume = -1;
        public bool Muted;
        public string OutputId = "";
        public string OutputName = "";
    }

    public class SceneResult
    {
        public readonly List<string> Done = new List<string>();
        public readonly List<string> Problems = new List<string>();
        public bool Saved;          // 퇴근: 설정을 새로 저장했는가 (이미 퇴근한 상태면 이전 저장을 지킨다)
        public bool HadSave;        // 작업 시작: 되돌릴 설정이 있었는가
        public bool Hibernated;     // 퇴근: 최대 절전 모드에 들어갔다가 돌아왔는가
        public bool HibernateFailed;
    }

    public static class SceneControl
    {
        // 실행 파일 옆에 둔다 (사용자가 직접 열어 볼 수 있게). 예: 깜빡이_장면.txt
        public static string SavePath
        {
            get { return Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "깜빡이_장면.txt"); }
        }

        // 장면은 한 번에 하나만 (화면 · 트레이 · Copilot 키가 같은 프로세스 안에서 겹치지 않게)
        static int running;
        public static bool Running { get { return Thread.VolatileRead(ref running) != 0; } }
        public static bool TryBegin() { return Interlocked.CompareExchange(ref running, 1, 0) == 0; }
        public static void End() { Interlocked.Exchange(ref running, 0); }

        public static SceneState Load()
        {
            try
            {
                if (!File.Exists(SavePath)) return null;
                var s = new SceneState();
                foreach (string raw in File.ReadAllLines(SavePath, Encoding.UTF8))
                {
                    int eq = raw.IndexOf('=');
                    if (eq <= 0 || raw.StartsWith("#")) continue;
                    string k = raw.Substring(0, eq).Trim(), v = raw.Substring(eq + 1).Trim();
                    int n;
                    bool isNum = int.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out n);
                    switch (k)
                    {
                        case "saved": s.SavedAt = v; break;
                        case "power1": if (isNum) s.Powers[1] = n; break;
                        case "power2": if (isNum) s.Powers[2] = n; break;
                        case "bright1": if (isNum) s.Brights[1] = n; break;
                        case "bright2": if (isNum) s.Brights[2] = n; break;
                        case "laptop": if (isNum) s.Brights[3] = n; break;
                        case "volume": if (isNum) s.Volume = n; break;
                        case "mute": s.Muted = v == "1"; break;
                        case "output": s.OutputId = v; break;
                        case "outputName": s.OutputName = v; break;
                    }
                }
                return s;
            }
            catch { return null; }
        }

        static bool Save(SceneState s)
        {
            try
            {
                var sb = new StringBuilder();
                sb.AppendLine("# 깜빡이 장면 — '퇴근' 때 저장한 설정, '작업 시작' 때 되돌린다. -1 은 읽지 못한 값.");
                sb.AppendLine("saved=" + s.SavedAt);
                foreach (int side in new[] { 1, 2 })
                {
                    int p, b;
                    sb.AppendLine("power" + side + "=" + (s.Powers.TryGetValue(side, out p) ? p : -1));
                    sb.AppendLine("bright" + side + "=" + (s.Brights.TryGetValue(side, out b) ? b : -1));
                }
                int lb;
                sb.AppendLine("laptop=" + (s.Brights.TryGetValue(3, out lb) ? lb : -1));
                sb.AppendLine("volume=" + s.Volume);
                sb.AppendLine("mute=" + (s.Muted ? "1" : "0"));
                sb.AppendLine("output=" + s.OutputId);
                sb.AppendLine("outputName=" + s.OutputName);
                File.WriteAllText(SavePath, sb.ToString(), new UTF8Encoding(false));
                return true;
            }
            catch { return false; }
        }

        // ---------------- 퇴근 ----------------
        public static SceneResult Leave(bool hibernate, Action<string> progress)
        {
            var r = new SceneResult();
            var sides = MonitorControl.FindSideMonitors();

            progress("지금 설정을 저장하는 중…");
            var s = new SceneState { SavedAt = DateTime.Now.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture) };
            foreach (var kv in sides)
            {
                s.Powers[kv.Key] = MonitorControl.ReadPower(kv.Value);
                int max;
                s.Brights[kv.Key] = MonitorControl.ReadBrightness(kv.Value, out max);
            }
            s.Brights[3] = MonitorControl.ReadLaptopBrightness();
            try
            {
                s.Volume = AudioControl.GetVolume();
                s.Muted = AudioControl.GetMute();
                foreach (var d in AudioControl.ListOutputs())
                    if (d.IsDefault) { s.OutputId = d.Id; s.OutputName = d.Name; }
            }
            catch { }

            // 이미 퇴근한 상태(켜진 모니터 없음 + 음소거)면 이전 저장을 덮어쓰지 않는다.
            // 그러지 않으면 퇴근을 두 번 눌렀을 때 '모두 꺼짐 · 음소거' 가 저장되어 작업 시작이 아무것도 켜지 않는다.
            bool anyOn = false;
            foreach (int p in s.Powers.Values) if (p == 1) anyOn = true;
            if (!anyOn && s.Muted && Load() != null) r.Done.Add("이미 퇴근한 상태라 이전 저장을 그대로 둠");
            else if (Save(s)) { r.Saved = true; r.Done.Add("설정 저장"); }
            else r.Problems.Add("설정을 저장하지 못했어요 (" + SavePath + ")");

            // 켜진 모니터만 끈다 (대기 04)
            foreach (var kv in sides)
            {
                int p;
                if (!s.Powers.TryGetValue(kv.Key, out p) || p != 1) continue;
                string name = MonitorControl.SideName(kv.Key) + " 모니터";
                progress(name + "를 끄는 중…");
                bool ok = MonitorControl.SetPower(kv.Value, false);
                int settled = ok ? MonitorControl.SettlePower(kv.Value, false) : -1;
                if (ok && MonitorControl.AlreadyInState(settled, false)) r.Done.Add(name + " 끔");
                else if (ok) r.Problems.Add(name + "가 아직 꺼지지 않았어요");
                else r.Problems.Add(name + "가 응답하지 않았어요");
                Thread.Sleep(150);
            }

            progress("음소거하는 중…");
            bool muted = false;
            try { muted = AudioControl.SetMute(true) && AudioControl.GetMute(); } catch { }
            if (muted) r.Done.Add("음소거"); else r.Problems.Add("음소거하지 못했어요");

            if (hibernate)
            {
                progress("최대 절전 모드로 들어가는 중…");
                Thread.Sleep(300);
                bool ok = false;
                // 세 번째 인자 true = 이 절전 동안 깨우기 타이머(Windows 업데이트 등)로 켜지지 않게 한다 (V_1.8:
                // 퇴근 뒤 35~74분 만에 저절로 깨어나는 일이 있었음). 전원 버튼·장치로 깨우는 것은 그대로.
                try { ok = Application.SetSuspendState(PowerState.Hibernate, false, true); } catch { }
                // 깨어나면 여기로 돌아온다
                if (ok) r.Hibernated = true; else r.HibernateFailed = true;
            }
            return r;
        }

        // ---------------- 작업 시작 ----------------
        public static SceneResult Start(Action<string> progress)
        {
            var r = new SceneResult();
            var saved = Load();
            r.HadSave = saved != null;
            var sides = MonitorControl.FindSideMonitors();

            // 1) 모니터 켜기: 저장이 있으면 그때 켜져 있던 모니터, 없으면 둘 다
            var toOn = new List<int>();
            foreach (int side in new[] { 1, 2 })
            {
                int p;
                if (saved == null || !saved.Powers.TryGetValue(side, out p) || p == 1 || p < 0) toOn.Add(side);
            }
            foreach (int side in toOn)
            {
                string name = MonitorControl.SideName(side) + " 모니터";
                SideMonitor m;
                if (!sides.TryGetValue(side, out m)) { r.Problems.Add(name + "를 찾지 못했어요"); continue; }
                if (MonitorControl.ReadPower(m) == 1) { r.Done.Add(name + " 이미 켜짐"); continue; }
                progress(name + "를 켜는 중…");
                bool ok = MonitorControl.SetPower(m, true);
                int settled = ok ? MonitorControl.SettlePower(m, true) : -1;
                if (ok && settled == 1) r.Done.Add(name + " 켬");
                else if (ok) r.Problems.Add(name + "가 아직 켜지지 않았어요");
                else r.Problems.Add(name + "가 응답하지 않았어요");
                Thread.Sleep(150);
            }

            // 2) 밝기 되돌리기 (저장한 값이 있을 때만)
            if (saved != null)
            {
                progress("밝기를 되돌리는 중…");
                foreach (var kv in saved.Brights)
                {
                    if (kv.Value < 0) continue;
                    if (kv.Key == 3)
                    {
                        if (MonitorControl.SetLaptopBrightness(kv.Value)) r.Done.Add("노트북 밝기 " + kv.Value);
                        else r.Problems.Add("노트북 밝기를 되돌리지 못했어요");
                        continue;
                    }
                    SideMonitor m;
                    if (!sides.TryGetValue(kv.Key, out m) || !toOn.Contains(kv.Key)) continue;   // 꺼 둔 모니터는 건드리지 않는다
                    string name = MonitorControl.SideName(kv.Key) + " 모니터";
                    // 막 켜진 모니터는 첫 명령을 놓칠 수 있어, 쓴 뒤 읽어 보고 다르면 한 번 더 쓴다
                    bool ok = MonitorControl.SetBrightness(m, kv.Value);
                    Thread.Sleep(150);
                    int max, now = MonitorControl.ReadBrightness(m, out max);
                    if (ok && now >= 0 && now != kv.Value) { MonitorControl.SetBrightness(m, kv.Value); Thread.Sleep(150); now = MonitorControl.ReadBrightness(m, out max); }
                    if (ok && (now == kv.Value || now < 0)) r.Done.Add(name + " 밝기 " + kv.Value);
                    else r.Problems.Add(name + " 밝기를 " + kv.Value + "(으)로 되돌리지 못했어요");
                }
            }

            // 3) 소리: 출력 장치를 먼저 되돌리고, 그 장치가 기본 출력이 된 것을 확인한 뒤 음량 · 음소거 (V_2.20)
            //    전에는 음량 · 음소거를 '지금' 기본 출력에 먼저 적용하고 출력을 바꿨다. 모니터가 대기인 동안 모니터 스피커(HDMI)가
            //    사라져 Windows 가 노트북 스피커로 넘어가 있으면, 노트북만 풀리고 퇴근 때 음소거한 HDMI 는 음소거로 남았다 (교차검증 4번).
            progress("소리를 되돌리는 중…");
            try
            {
                bool onSaved = true;   // 지금 기본 출력이 저장한 출력인가 (아니면 저장한 음량을 다른 장치에 쓰지 않는다)
                if (saved != null && saved.OutputId.Length > 0)
                {
                    // 모니터 스피커(HDMI)는 모니터가 켜진 뒤 몇 초 늦게 나타날 수 있어 6초까지 기다린다
                    bool present = false;
                    DateTime end = DateTime.Now.AddSeconds(6);
                    while (true)
                    {
                        foreach (var d in AudioControl.ListOutputs())
                        {
                            if (d.Id != saved.OutputId) continue;
                            present = true;
                            if (!d.IsDefault) AudioControl.SetDefaultOutput(d.Id);
                        }
                        if (present || DateTime.Now >= end) break;
                        Thread.Sleep(1000);
                    }
                    onSaved = present && IsDefaultOutput(saved.OutputId);
                    string oname = saved.OutputName.Length > 0 ? saved.OutputName : "저장한 출력 장치";
                    if (onSaved) r.Done.Add("출력 " + oname);
                    else if (!present) r.Problems.Add(oname + "를 찾지 못했어요");
                    else r.Problems.Add(oname + "로 바꾸지 못했어요");
                }

                if (saved != null && saved.Volume >= 0)
                {
                    if (!onSaved) r.Done.Add("음량은 그대로 둠 (저장한 출력이 아니라서)");
                    else if (AudioControl.SetVolume(saved.Volume)) r.Done.Add("음량 " + saved.Volume);
                    else r.Problems.Add("음량을 되돌리지 못했어요");
                }
                // 음소거는 저장한 출력을 못 찾아도 되돌린다 (퇴근 때 걸린 음소거를 풀어 지금 출력으로라도 소리가 나게)
                bool wantMute = saved != null && saved.Muted;
                if (AudioControl.SetMute(wantMute)) r.Done.Add(wantMute ? "음소거 유지" : "음소거 풀기");
                else r.Problems.Add("음소거를 바꾸지 못했어요");
            }
            catch { r.Problems.Add("소리 설정을 바꾸지 못했어요"); }

            return r;
        }

        // 출력 장치를 바꾼 직후 Windows 가 기본 출력으로 알려 줄 때까지 잠깐 기다려 확인한다 (최대 2초)
        static bool IsDefaultOutput(string id)
        {
            DateTime end = DateTime.Now.AddSeconds(2);
            while (true)
            {
                foreach (var d in AudioControl.ListOutputs())
                    if (d.Id == id && d.IsDefault) return true;
                if (DateTime.Now >= end) return false;
                Thread.Sleep(250);
            }
        }
    }
}
