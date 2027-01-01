// 깜빡이 장면: 여러 동작을 한 번에 (V_1.7)
//   퇴근      = 지금 설정 저장 → 켜진 모니터 끄기(대기 04) → 음소거 → 최대 절전 모드
//   작업 시작 = 퇴근 때 켜져 있던 모니터 켜기 → 저장한 밝기 · 음량 · 음소거 · 출력 장치로 되돌리기
// 화면(UI)과 명령줄(scene 1 / scene 2)이 같은 코드를 쓴다. 모든 함수는 백그라운드 스레드에서 부른다.
// 장치는 IDevices 로만 만진다 (V_3.0): 화면에서는 장치 서비스의 작업 스레드가, 명령줄에서는 RealDevices 로 직접 부른다.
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

        // 저장하지 못했고 지우지도 못한 예전 파일의 고친 시각. 그 파일은 되돌리기에 쓰지 않는다 (V_3.4, 교차검증 3번)
        static DateTime? staleFile;

        public static SceneState Load()
        {
            try
            {
                if (!File.Exists(SavePath)) return null;
                if (staleFile != null && File.GetLastWriteTimeUtc(SavePath) == staleFile) return null;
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

        // 임시 파일에 다 쓴 뒤 바꿔 끼운다 → 도중에 끊겨도 반만 써진 저장이 남지 않는다 (V_3.4)
        static bool Save(SceneState s)
        {
            string temp = SavePath + ".tmp";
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
                File.WriteAllText(temp, sb.ToString(), new UTF8Encoding(false));
                if (File.Exists(SavePath)) File.Replace(temp, SavePath, null);
                else File.Move(temp, SavePath);
                staleFile = null;
                return true;
            }
            catch { return false; }
            finally { try { File.Delete(temp); } catch { } }
        }

        // OneDrive 동기화 등이 파일을 잠깐 잡고 있을 수 있어 세 번까지. 끝내 못 쓰면 예전 저장을 버린다:
        // 남겨 두면 다음 '작업 시작' 이 며칠 전 설정으로 되돌린다.
        static bool SaveOrDiscardOld(IDevices d, SceneState s)
        {
            for (int i = 0; i < 3; i++)
            {
                if (i > 0) d.Pause(300);
                if (Save(s)) return true;
            }
            try { File.Delete(SavePath); staleFile = null; }   // 없는 파일을 지우는 것은 오류가 아니다
            catch { try { staleFile = File.GetLastWriteTimeUtc(SavePath); } catch { } }
            return false;
        }

        // ---------------- 퇴근 ----------------
        // 명령줄용: 실제 장치로
        public static SceneResult Leave(bool hibernate, Action<string> progress) { return Leave(RealDevices.Instance, hibernate, progress); }

        // 장면이 한 번에 하나만 도는 것은 장치 서비스가 지킨다 (V_3.0: 예전 SceneControl.Running 대신 스냅숏의 Scene)
        internal static SceneResult Leave(IDevices d, bool hibernate, Action<string> progress)
        {
            var r = new SceneResult();
            var sides = d.SidesFrom(d.EnumMonitors());

            progress("지금 설정을 저장하는 중…");
            var s = new SceneState { SavedAt = DateTime.Now.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture) };
            foreach (var kv in sides)
            {
                s.Powers[kv.Key] = d.ReadPower(kv.Value);
                s.Brights[kv.Key] = d.ReadBrightness(kv.Value);
            }
            s.Brights[3] = d.ReadLaptopBrightness();
            try
            {
                s.Volume = d.GetVolume();
                bool m;
                d.TryGetMute(out m);
                s.Muted = m;
                foreach (var o in d.ListOutputs())
                    if (o.IsDefault) { s.OutputId = o.Id; s.OutputName = o.Name; }
            }
            catch { }

            // 이미 퇴근한 상태(켜진 모니터 없음 + 음소거)면 이전 저장을 덮어쓰지 않는다.
            // 그러지 않으면 퇴근을 두 번 눌렀을 때 '모두 꺼짐 · 음소거' 가 저장되어 작업 시작이 아무것도 켜지 않는다.
            bool anyOn = false;
            foreach (int p in s.Powers.Values) if (p == 1) anyOn = true;
            // 이전 저장이 없어도(저장에 실패해 버렸을 때 등) 마찬가지로 저장하지 않는다 → 작업 시작이 모니터를 모두 켠다 (V_3.4)
            if (!anyOn && s.Muted) r.Done.Add(Load() != null ? "이미 퇴근한 상태라 이전 저장을 그대로 둠" : "이미 퇴근한 상태라 저장하지 않음");
            else if (SaveOrDiscardOld(d, s)) { r.Saved = true; r.Done.Add("설정 저장"); }
            else r.Problems.Add("설정을 저장하지 못했어요 (" + SavePath + ")");

            // 켜진 모니터만 끈다 (대기 04)
            foreach (var kv in sides)
            {
                int p;
                if (!s.Powers.TryGetValue(kv.Key, out p) || p != 1) continue;
                string name = MonitorControl.SideName(kv.Key) + " 모니터";
                progress(name + "를 끄는 중…");
                bool ok = d.SetPower(kv.Value, false);
                int settled = ok ? d.SettlePower(kv.Value, false) : -1;
                if (ok && MonitorControl.AlreadyInState(settled, false)) r.Done.Add(name + " 끔");
                else if (ok) r.Problems.Add(name + "가 아직 꺼지지 않았어요");
                else r.Problems.Add(name + "가 응답하지 않았어요");
                d.Pause(150);
            }

            progress("음소거하는 중…");
            bool muted = false;
            try { bool now; muted = d.SetMute(true) && d.TryGetMute(out now) && now; } catch { }
            if (muted) r.Done.Add("음소거"); else r.Problems.Add("음소거하지 못했어요");

            if (hibernate)
            {
                progress("최대 절전 모드로 들어가는 중…");
                d.Pause(300);
                // 깨우기 타이머(Windows 업데이트 등)로는 켜지지 않게 들어간다 (V_1.8: 퇴근 뒤 35~74분 만에 저절로 깨어나는 일이 있었음).
                // 전원 버튼·장치로 깨우는 것은 그대로. → RealDevices.Hibernate
                bool ok = d.Hibernate();
                // 깨어나면 여기로 돌아온다
                if (ok) r.Hibernated = true; else r.HibernateFailed = true;
            }
            return r;
        }

        // ---------------- 작업 시작 ----------------
        // 명령줄용: 실제 장치 · 저장 파일로
        public static SceneResult Start(Action<string> progress) { return Start(RealDevices.Instance, Load(), progress); }

        internal static SceneResult Start(IDevices d, Action<string> progress) { return Start(d, Load(), progress); }

        // saved = 퇴근 때 저장한 설정 (없으면 null). 시험 프로그램은 파일 대신 직접 넣는다.
        internal static SceneResult Start(IDevices d, SceneState saved, Action<string> progress)
        {
            var r = new SceneResult();
            r.HadSave = saved != null;
            var sides = d.SidesFrom(d.EnumMonitors());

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
                if (d.ReadPower(m) == 1) { r.Done.Add(name + " 이미 켜짐"); continue; }
                progress(name + "를 켜는 중…");
                bool ok = d.SetPower(m, true);
                int settled = ok ? d.SettlePower(m, true) : -1;
                if (ok && settled == 1) r.Done.Add(name + " 켬");
                else if (ok) r.Problems.Add(name + "가 아직 켜지지 않았어요");
                else r.Problems.Add(name + "가 응답하지 않았어요");
                d.Pause(150);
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
                        if (d.SetLaptopBrightness(kv.Value)) r.Done.Add("노트북 밝기 " + kv.Value);
                        else r.Problems.Add("노트북 밝기를 되돌리지 못했어요");
                        continue;
                    }
                    SideMonitor m;
                    if (!sides.TryGetValue(kv.Key, out m) || !toOn.Contains(kv.Key)) continue;   // 꺼 둔 모니터는 건드리지 않는다
                    string name = MonitorControl.SideName(kv.Key) + " 모니터";
                    // 막 켜진 모니터는 첫 명령을 놓칠 수 있어, 쓴 뒤 읽어 보고 다르면 한 번 더 쓴다
                    bool ok = d.SetBrightness(m, kv.Value);
                    d.Pause(150);
                    int now = d.ReadBrightness(m);
                    if (ok && now >= 0 && now != kv.Value) { d.SetBrightness(m, kv.Value); d.Pause(150); now = d.ReadBrightness(m); }
                    if (ok && (now == kv.Value || now < 0)) r.Done.Add(name + " 밝기 " + kv.Value);
                    else r.Problems.Add(name + " 밝기를 " + kv.Value + "(으)로 되돌리지 못했어요");
                }
            }

            // 3) 소리: 출력 장치를 먼저 되돌리고, 그 장치가 기본 출력이 된 것을 확인한 뒤 음량 · 음소거 (V_2.20)
            //    전에는 음량 · 음소거를 '지금' 기본 출력에 먼저 적용하고 출력을 바꿨다. 모니터가 대기인 동안 모니터 스피커(HDMI)가
            //    사라져 Windows 가 노트북 스피커로 넘어가 있으면, 노트북만 풀리고 퇴근 때 음소거한 HDMI 는 음소거로 남았다 (교차검증 4번).
            //    출력 · 음량 · 음소거는 따로 감싼다: 출력 목록을 읽다 예외가 나도 음소거는 풀어야 소리가 난다 (CodeRabbit #23)
            progress("소리를 되돌리는 중…");
            bool onSaved = true;   // 지금 기본 출력이 저장한 출력인가 (아니면 저장한 음량을 다른 장치에 쓰지 않는다)
            try
            {
                if (saved != null && saved.OutputId.Length > 0)
                {
                    // 모니터 스피커(HDMI)는 모니터가 켜진 뒤 몇 초 늦게 나타날 수 있어 6초까지(1초씩 6번) 기다린다
                    bool readable = false, present = false, switched = true;   // switched = 바꾸기 명령의 결과 (이미 기본 출력이면 바꾸지 않으므로 true)
                    for (int i = 0; ; i++)
                    {
                        // 모니터가 막 켜질 때는 목록을 잠깐 못 읽을 수 있다 → 그만두지 않고 다음 차례에 다시 (V_3.4)
                        var outs = TryListOutputs(d);
                        if (outs != null) readable = true;
                        foreach (var o in outs ?? new List<AudioDevice>())
                        {
                            if (o.Id != saved.OutputId) continue;
                            present = true;
                            if (!o.IsDefault) switched = d.SetDefaultOutput(o.Id);
                        }
                        if (present || i >= 6) break;
                        d.Pause(1000);
                    }
                    onSaved = present && IsDefaultOutput(d, saved.OutputId);
                    string oname = saved.OutputName.Length > 0 ? saved.OutputName : "저장한 출력 장치";
                    // 확인은 멀티미디어 출력만 본다. 일반(콘솔) 출력이 안 바뀌었으면 바꾸기 명령이 실패로 알려 준다 (CodeRabbit #23)
                    if (onSaved && switched) r.Done.Add("출력 " + oname);
                    else if (onSaved) r.Problems.Add("출력이 " + oname + "로 일부만 바뀌었어요");
                    else if (!readable) r.Problems.Add("출력 장치를 읽지 못했어요");
                    else if (!present) r.Problems.Add(oname + "를 찾지 못했어요");
                    else r.Problems.Add(oname + "로 바꾸지 못했어요");
                }
            }
            catch { onSaved = false; r.Problems.Add("출력 장치를 되돌리지 못했어요"); }

            try
            {
                if (saved != null && saved.Volume >= 0)
                {
                    if (!onSaved) r.Done.Add("음량은 그대로 둠 (저장한 출력이 아니라서)");
                    else if (d.SetVolume(saved.Volume)) r.Done.Add("음량 " + saved.Volume);
                    else r.Problems.Add("음량을 되돌리지 못했어요");
                }
            }
            catch { r.Problems.Add("음량을 되돌리지 못했어요"); }

            try
            {
                // 음소거는 저장한 출력을 못 찾아도 되돌린다 (퇴근 때 걸린 음소거를 풀어 지금 출력으로라도 소리가 나게)
                bool wantMute = saved != null && saved.Muted;
                if (d.SetMute(wantMute)) r.Done.Add(wantMute ? "음소거 유지" : "음소거 풀기");
                else r.Problems.Add("음소거를 바꾸지 못했어요");
            }
            catch { r.Problems.Add("음소거를 바꾸지 못했어요"); }

            return r;
        }

        // 읽지 못하면 null
        static List<AudioDevice> TryListOutputs(IDevices d)
        {
            try { return d.ListOutputs(); }
            catch { return null; }
        }

        // 출력 장치를 바꾼 직후 Windows 가 기본 출력으로 알려 줄 때까지 잠깐 기다려 확인한다 (최대 2초: 0.25초씩 8번)
        static bool IsDefaultOutput(IDevices d, string id)
        {
            for (int i = 0; ; i++)
            {
                foreach (var o in TryListOutputs(d) ?? new List<AudioDevice>())
                    if (o.Id == id && o.IsDefault) return true;
                if (i >= 8) return false;
                d.Pause(250);
            }
        }
    }
}
