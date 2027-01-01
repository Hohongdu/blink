// 깜빡이 장치 서비스 시험 (V_3.0) — 가짜 장치로만 돈다. 실제 모니터 · 소리에는 아무것도 보내지 않는다.
//   컴파일: .github/scripts/compile-windows.ps1 이 앱 소스 + 이 파일을 /main:SideMonitorSwitch.DeviceTests 로 묶어 실행한다 (CI 도 같음).
//   시나리오는 교차검증(Codex 0322) 의 조건을 그대로 옮겼다.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;

namespace SideMonitorSwitch
{
    class FakeMon
    {
        public SideMonitor M;
        public int Power = 1;        // 1 켜짐, 4 대기
        public int Bright = 50;
        public bool Respond = true;  // false = DDC 응답 없음
        public bool FailWrite;       // 밝기 쓰기 실패
        public Action OnWrite;       // 밝기를 쓰는 순간 한 번 부름 (성공 · 실패가 정해지기 전)
        public Action OnRead;        // 밝기를 읽는 순간 한 번 부름 (그 사이 화면에서 새 값이 들어오는 경우를 흉내)
    }

    class FakeOut
    {
        public string Id, Name;
        public int Volume = 50;
        public bool Mute;
    }

    // 가짜 BIOS 충전 설정 (V_3.3)
    class FakeCharge : IChargeSetting
    {
        public string Value = ChargeLimit.FullValue;
        public string[] Options = { ChargeLimit.CareValue, ChargeLimit.FullValue, "", null };
        public bool Missing, ReadOnly, Locked, Refuse, Ignore;   // Refuse = 쓰기 거절, Ignore = 받았다고 하고 바꾸지 않음
        public int SlowReads;                                    // 쓴 뒤 이만큼은 옛 값이 읽힘
        public readonly List<string> Writes = new List<string>();
        string pending;

        public bool Read(out string current, out string[] options, out bool readOnly)
        {
            if (pending != null && SlowReads-- <= 0) { Value = pending; pending = null; }
            current = Value; options = Options; readOnly = ReadOnly;
            return !Missing;
        }
        public bool PasswordSet() { return Locked; }
        public bool Write(string value)
        {
            Writes.Add(value);
            if (Refuse) return false;
            if (!Ignore) pending = value;
            return true;
        }
        public void Pause(int ms) { }
    }

    class FakeDevices : IDevices
    {
        public readonly Dictionary<int, FakeMon> Mons = new Dictionary<int, FakeMon>();
        public int Laptop = 50;
        public readonly List<FakeOut> Outs = new List<FakeOut>();
        public string Default = "";
        public bool ThrowOnOutput;
        public bool ThrowOnList;     // 출력 목록 읽기 예외
        public int ThrowLists;       // 앞으로 이만큼만 목록 읽기 예외
        public bool FailMuteWrite;   // 음소거 쓰기 실패
        public Action OnVolume;      // 음량을 쓰는 순간 한 번 부름
        public bool FailVolume;      // 음량 쓰기 실패
        public bool ThrowOnVolume;   // 음량 쓰기 예외
        public Action VolumeNote, OutputsNote;   // 듣고 있는 알림 (null = 듣지 않음)
        public string Heard;         // 음량 알림을 듣고 있는 출력
        public int Watches, VolumeReads, PowerReads, Follows;
        public int FailWatches, FailFollows, FailReads;   // 앞으로 이만큼 실패
        public bool FailMuteRead;
        public bool PartialOutput;   // 기본 출력이 일부만 바뀜: 멀티미디어는 바뀌었지만 결과는 실패
        public readonly List<string> Log = new List<string>();   // 장치에 보낸 쓰기 명령 (순서대로)

        public FakeMon AddMon(int side, int power, int bright)
        {
            var f = new FakeMon { Power = power, Bright = bright, M = new SideMonitor { Side = side, Device = @"\\.\FAKE" + side, Model = "FAKE" + side } };
            Mons[side] = f;
            return f;
        }

        public FakeOut AddOut(string id, int volume, bool mute)
        {
            var o = new FakeOut { Id = id, Name = id.ToUpperInvariant(), Volume = volume, Mute = mute };
            Outs.Add(o);
            return o;
        }

        FakeMon Find(SideMonitor m) { foreach (var f in Mons.Values) if (f.M == m) return f; return null; }
        FakeOut Cur { get { return Outs.FirstOrDefault(o => o.Id == Default); } }

        public List<SideMonitor> EnumMonitors() { return Mons.Values.Select(f => f.M).ToList(); }
        public Dictionary<int, SideMonitor> SidesFrom(List<SideMonitor> all) { var d = new Dictionary<int, SideMonitor>(); foreach (var m in all) d[m.Side] = m; return d; }
        public int ReadPower(SideMonitor m) { PowerReads++; var f = Find(m); return f == null || !f.Respond ? -1 : f.Power; }
        public bool SetPower(SideMonitor m, bool on)
        {
            Log.Add("power " + m.Side + " " + (on ? "01" : "04"));
            var f = Find(m);
            if (f == null) return false;
            f.Power = on ? 1 : 4;
            f.Respond = true;
            return true;
        }
        public int SettlePower(SideMonitor m, bool on) { return ReadPower(m); }
        public int ReadBrightness(SideMonitor m)
        {
            var f = Find(m);
            if (f != null && f.OnRead != null) { var hook = f.OnRead; f.OnRead = null; hook(); }
            return f == null || !f.Respond || f.Power != 1 ? -1 : f.Bright;
        }
        public bool SetBrightness(SideMonitor m, int value)
        {
            Log.Add("bright " + m.Side + " " + value);
            var f = Find(m);
            if (f != null && f.OnWrite != null) { var hook = f.OnWrite; f.OnWrite = null; hook(); }
            if (f == null || f.FailWrite) return false;
            f.Bright = value;
            return true;
        }
        public int ReadLaptopBrightness() { return Laptop; }
        public bool SetLaptopBrightness(int value) { Log.Add("bright 3 " + value); Laptop = value; return true; }

        // 바깥(Windows)에서 바꾼 것처럼: 그 출력을 듣고 있을 때만 알림이 간다
        public void OutsideVolume(string id, int volume, bool mute)
        {
            var o = Outs.First(x => x.Id == id);
            o.Volume = volume; o.Mute = mute;
            if (Heard == id && VolumeNote != null) VolumeNote();
        }
        public void OutsideOutput(string id) { Default = id; if (OutputsNote != null) OutputsNote(); }
        public void WatchSound(Action volumeChanged, Action outputsChanged) 
        {
            StopWatching();
            if (FailWatches > 0) { FailWatches--; throw new InvalidOperationException("가짜 알림 등록 예외"); }
            Watches++; VolumeNote = volumeChanged; OutputsNote = outputsChanged;
        }
        public bool FollowDefaultOutput()
        {
            Follows++;
            if (FailFollows > 0) { FailFollows--; Heard = null; return false; }
            Heard = Default;
            return true;
        }
        public void StopWatching() { VolumeNote = null; OutputsNote = null; Heard = null; }

        public int GetVolume() { VolumeReads++; if (FailReads > 0) { FailReads--; return -1; } var c = Cur; return c == null ? -1 : c.Volume; }
        public bool SetVolume(int percent)
        {
            var c = Cur;
            Log.Add("volume " + (c == null ? "-" : c.Id) + " " + percent);
            if (ThrowOnVolume) throw new InvalidOperationException("가짜 음량 예외");
            if (OnVolume != null) { var hook = OnVolume; OnVolume = null; hook(); }
            if (c == null || FailVolume) return false;
            c.Volume = percent;
            return true;
        }
        public bool TryGetMute(out bool mute) { if (FailMuteRead) { mute = false; return false; } var c = Cur; mute = c != null && c.Mute; return c != null; }
        public bool SetMute(bool mute) { var c = Cur; Log.Add("mute " + (c == null ? "-" : c.Id) + " " + (mute ? 1 : 0)); if (c == null || FailMuteWrite) return false; c.Mute = mute; return true; }
        public bool ToggleMute(out bool read, out bool muted)
        {
            var c = Cur;
            read = c != null;
            muted = c != null && c.Mute;
            if (c == null) return false;
            c.Mute = !c.Mute;
            muted = c.Mute;
            Log.Add("mute " + c.Id + " " + (c.Mute ? 1 : 0));
            return true;
        }
        public List<AudioDevice> ListOutputs()
        {
            if (ThrowOnList) throw new InvalidOperationException("가짜 목록 예외");
            if (ThrowLists > 0) { ThrowLists--; throw new InvalidOperationException("가짜 목록 예외"); }
            return Outs.Select(o => new AudioDevice { Id = o.Id, Name = o.Name, IsDefault = o.Id == Default }).ToList();
        }
        public bool SetDefaultOutput(string id)
        {
            if (ThrowOnOutput) throw new InvalidOperationException("가짜 장치 예외");
            Log.Add("output " + id);
            if (!Outs.Any(o => o.Id == id)) return false;
            Default = id;
            return !PartialOutput;
        }
        public bool Hibernate() { Log.Add("hibernate"); return true; }
        public void Pause(int ms) { }
    }

    static class DeviceTests
    {
        static int passed, failed;
        static List<string> messages = new List<string>();

        static void Check(bool ok, string name)
        {
            if (ok) passed++; else failed++;
            Console.WriteLine((ok ? "  통과  " : "  실패  ") + name);
        }

        static DeviceService Make(FakeDevices f)
        {
            messages = new List<string>();
            var s = new DeviceService(f, delegate (Action a) { a(); }, false);
            s.Message += delegate (string text, Tone tone) { messages.Add(text); };
            s.Refresh();
            s.RunQueued();
            f.Log.Clear();
            return s;
        }

        static bool Said(string part) { return messages.Any(m => m.Contains(part)); }
        // 다시 시도 타이머가 줄을 세우면 실행하며, cond 가 될 때까지 (길어도 2초) 기다린다
        static bool Until(DeviceService s, Func<bool> cond)
        {
            for (int i = 0; i < 200 && !cond(); i++) { System.Threading.Thread.Sleep(10); s.RunQueued(); }
            return cond();
        }
        static int Index(FakeDevices f, string entry) { return f.Log.IndexOf(entry); }

        static FakeDevices TwoMonitors()
        {
            var f = new FakeDevices();
            f.AddMon(1, 1, 50);
            f.AddMon(2, 1, 50);
            f.AddOut("hdmi", 50, false);
            f.AddOut("spk", 30, false);
            f.Default = "hdmi";
            return f;
        }

        static void NeverStandby05(FakeDevices f, string where)
        {
            Check(f.Log.Where(l => l.StartsWith("power ")).All(l => l.EndsWith(" 01") || l.EndsWith(" 04")), where + ": 전원은 01 · 04 만 보냄");
        }

        static int Main()
        {
            Console.OutputEncoding = new UTF8Encoding(false);
            Console.WriteLine("깜빡이 장치 서비스 시험 (가짜 장치)");

            // 0) 실제 장치 코드의 대기 명령이 04 인지 (05 = 완전히 끔은 다시 켤 수 없어 쓰지 않음)
            var standby = typeof(MonitorControl).GetField("PowerStandby", BindingFlags.NonPublic | BindingFlags.Static);
            Check(standby != null && Convert.ToInt32(standby.GetRawConstantValue()) == 4, "MonitorControl.PowerStandby == 04");

            // ---------------- 전원 (Codex 0322 의 다섯 경우) ----------------
            {
                var f = TwoMonitors(); var s = Make(f);
                f.Mons[1].Power = 4;   // 화면에는 켜짐이지만 모니터가 스스로 대기로
                Check(s.TogglePower(1), "전원: 받아들임");
                s.RunQueued();
                Check(Index(f, "power 1 01") >= 0 && f.Mons[1].Power == 1, "전원: 화면 켜짐 · 실제 대기 → 켜기(01)");
                Check(s.Snapshot.Powers[1] == 1 && !s.Snapshot.Busy, "전원: 끝나면 스냅숏 켜짐 · 잠금 풀림");
                NeverStandby05(f, "전원 1");
            }
            {
                var f = TwoMonitors(); var s = Make(f);
                f.Mons[1].Respond = false;
                s.TogglePower(1); s.RunQueued();
                Check(Index(f, "power 1 01") >= 0, "전원: 응답 없음 → 켜기(01)");
                Check(Said("전원 상태를 읽지 못해 켜기를 시도했어요"), "전원: 응답 없음이면 '켜기를 시도' 라고 알림");
            }
            {
                var f = TwoMonitors(); var s = Make(f);
                s.TogglePower(2); s.RunQueued();
                Check(Index(f, "power 2 04") >= 0 && f.Mons[2].Power == 4, "전원: 켜짐 → 대기(04)");
                NeverStandby05(f, "전원 3");
            }
            {
                var f = new FakeDevices(); f.AddMon(1, 1, 50); var s = Make(f);
                f.AddMon(2, 4, 50);   // 스냅숏에 없는, 새로 연결된 대기 모니터
                Check(s.TogglePower(2), "전원: 스냅숏에 없는 모니터도 받아들임");
                s.RunQueued();
                Check(Index(f, "power 2 01") >= 0, "전원: 새로 연결된 대기 모니터 → 켜기(01)");
            }
            {
                var f = TwoMonitors(); var s = Make(f);
                f.Mons.Remove(2);   // 연결 해제
                s.TogglePower(2); s.RunQueued();
                Check(!f.Log.Any(l => l.StartsWith("power 2")), "전원: 연결 해제 → 명령 없음");
                Check(Said("찾지 못했어요"), "전원: 연결 해제 → '찾지 못했어요'");
            }
            {
                var f = TwoMonitors(); var s = Make(f);
                Check(s.TogglePower(1), "잠금: 전원 바꾸기 시작");
                Check(!s.TogglePower(2) && !s.SetLevel(1, 10) && !s.ToggleMute(), "잠금: 전원 바꾸는 동안 다른 명령은 받지 않음");
                s.RunQueued();
                Check(s.SetLevel(1, 10), "잠금: 끝나면 다시 받음");
                s.RunQueued();
            }

            // ---------------- 음소거 ----------------
            {
                var f = TwoMonitors(); var s = Make(f);
                f.Outs[0].Mute = true;   // 노트북 음소거 키 · Windows 음량 창으로 바깥에서 음소거
                s.ToggleMute(); s.RunQueued();
                Check(!f.Outs[0].Mute && !s.Snapshot.Muted, "음소거: 바깥에서 바뀐 상태를 새로 읽고 뒤집음 (풀기)");
                Check(Said("음소거를 풀었어요"), "음소거: '풀었어요' 라고 알림");
            }
            {
                var f = TwoMonitors(); var s = Make(f);
                s.ToggleMute(); s.ToggleMute(); s.RunQueued();
                Check(!f.Outs[0].Mute && f.Log.Count(l => l.StartsWith("mute hdmi")) == 2, "음소거: 빠르게 두 번 → 차례로 두 번 뒤집힘");
            }

            // ---------------- 밝기 · 음량 ----------------
            {
                var f = TwoMonitors(); var s = Make(f);
                for (int v = 11; v <= 15; v++) s.SetLevel(1, v);   // 끄는 동안 다섯 번
                Check(s.Snapshot.Brights[1] == 15, "밝기: 화면 값은 바로 마지막 값");
                s.RunQueued();
                Check(f.Log.Count(l => l.StartsWith("bright 1 ")) == 1 && f.Mons[1].Bright == 15, "밝기: 장치에는 마지막 값 한 번만");
            }
            {
                var f = TwoMonitors(); var s = Make(f);
                s.SetLevel(1, 40);
                f.Mons[1].OnRead = delegate { s.SetLevel(1, 77); };   // 쓰고 확인하려고 읽는 순간 화면에서 새 값
                s.RunQueued();
                Check(f.Mons[1].Bright == 77 && s.Snapshot.Brights[1] == 77, "밝기: 확인 읽기 중에 온 새 값도 잃지 않고 이어서 씀");
            }
            {
                var f = TwoMonitors(); var s = Make(f);
                s.SetLevel(1, 10); s.SetLevel(2, 20); s.SetLevel(3, 30);
                s.RunQueued();
                Check(f.Mons[1].Bright == 10 && f.Mons[2].Bright == 20 && f.Laptop == 30, "밝기: 세 대상 연속 요청 모두 반영 (7번)");
            }
            {
                var f = TwoMonitors(); f.Laptop = 60; f.Mons[1].Bright = 30; f.Mons[2].Bright = 30; var s = Make(f);
                f.Mons[1].FailWrite = true;
                s.SetLevel(1, 60); s.SetLevel(2, 60);   // 밝기 통일
                s.RunQueued();
                Check(f.Mons[2].Bright == 60, "밝기 통일: 왼쪽이 실패해도 오른쪽은 씀 (9번)");
                Check(s.Snapshot.Brights[1] == 30 && s.Snapshot.Brights[2] == 60, "밝기 통일: 실패한 쪽은 다시 읽은 값으로");
                Check(Said("왼쪽 모니터 밝기 — 응답이 없어요") && Said("오른쪽 모니터 밝기 60"), "밝기 통일: 실패 · 성공을 각각 알림");
            }
            {
                // 왼쪽 쓰기가 실패한 뒤 오른쪽을 쓰는 동안 왼쪽을 다시 조절 (CodeRabbit #24)
                var f = TwoMonitors(); var s = Make(f);
                f.Mons[1].FailWrite = true;
                f.Mons[2].OnWrite = delegate { f.Mons[1].FailWrite = false; s.SetLevel(1, 80); };
                s.SetLevel(1, 60); s.SetLevel(2, 60);
                s.RunQueued();
                Check(f.Mons[1].Bright == 80 && s.Snapshot.Brights[1] == 80 && f.Mons[2].Bright == 60, "밝기: 실패한 뒤 다시 조절한 값도 씀");
            }
            {
                // 왼쪽 쓰기가 실패하는 도중에 온 새 값
                var f = TwoMonitors(); var s = Make(f);
                f.Mons[1].FailWrite = true;
                f.Mons[1].OnWrite = delegate { s.SetLevel(1, 80); };
                s.SetLevel(1, 60);
                s.RunQueued();
                Check(Index(f, "bright 1 80") >= 0, "밝기: 실패하는 도중에 온 새 값도 버리지 않음");
                Check(f.Log.Count(l => l.StartsWith("bright 1 ")) == 2 && s.Snapshot.Brights[1] == 50, "밝기: 계속 실패하면 요청마다 한 번만 쓰고 실제 값으로 돌아감");
            }
            {
                // 왼쪽이 계속 실패하며 다시 조절돼도 오른쪽이 먼저
                var f = TwoMonitors(); var s = Make(f);
                f.Mons[1].FailWrite = true;
                f.Mons[1].OnWrite = delegate { s.SetLevel(1, 80); };
                s.SetLevel(1, 60); s.SetLevel(2, 60);
                s.RunQueued();
                int right = Index(f, "bright 2 60"), retry = Index(f, "bright 1 80");
                Check(right >= 0 && retry > right, "밝기: 실패한 쪽을 다시 쓰기 전에 다른 대상을 먼저 씀");
            }
            {
                var f = TwoMonitors(); f.Outs[0].Mute = true; var s = Make(f);
                s.SetLevel(4, 33); s.RunQueued();
                Check(f.Outs[0].Volume == 33 && !f.Outs[0].Mute && !s.Snapshot.Muted, "음량: 바꾸면 음소거도 풀림 (Windows 음량 키와 같음)");
            }

            {
                // 음소거 중에 지금과 같은 음량을 고름 (CodeRabbit #24)
                var f = TwoMonitors(); f.Outs[0].Mute = true; var s = Make(f);
                s.SetLevel(4, 50); s.RunQueued();
                Check(!f.Outs[0].Mute && !s.Snapshot.Muted && s.Snapshot.Volume == 50, "음량: 음소거 중 같은 음량을 골라도 실제 음소거가 풀림");
            }
            {
                // 음량 → 음소거 → 음량을 처리하기 전에 연달아 (CodeRabbit #24)
                var f = TwoMonitors(); var s = Make(f);
                s.SetLevel(4, 40); s.ToggleMute(); s.SetLevel(4, 60);
                s.RunQueued();
                Check(f.Outs[0].Volume == 60 && !f.Outs[0].Mute && !s.Snapshot.Muted && s.Snapshot.Volume == 60, "음량 · 음소거: 음량 → 음소거 → 음량이면 끝에 음소거가 풀려 있음");
            }
            {
                var f = TwoMonitors(); var s = Make(f);
                s.SetLevel(4, 40); s.ToggleMute();
                s.RunQueued();
                Check(f.Outs[0].Volume == 40 && f.Outs[0].Mute && s.Snapshot.Muted && s.Snapshot.Volume == 40, "음량 · 음소거: 음량 → 음소거면 음량을 쓰고 음소거");
            }
            {
                var f = TwoMonitors(); var s = Make(f);
                s.SetLevel(4, 40); s.ToggleMute(); s.SetLevel(4, 60); s.ToggleMute();
                s.RunQueued();
                Check(f.Outs[0].Volume == 60 && f.Outs[0].Mute && s.Snapshot.Muted && s.Snapshot.Volume == 60, "음량 · 음소거: 번갈아 두 번이면 마지막 음소거가 남음");
            }
            {
                // 음소거 뒤의 음량은 그 뒤에 부른 장면보다 먼저 써야 한다 (퇴근 뒤에 쓰면 음소거가 풀린다)
                var f = TwoMonitors(); var s = Make(f);
                s.SetLevel(4, 40); s.ToggleMute(); s.SetLevel(4, 60);
                s.RunScene(delegate (IDevices d) { d.SetMute(true); return new SceneResult(); }, delegate (SceneResult r) { }, false);
                s.RunQueued();
                Check(f.Outs[0].Volume == 60 && f.Outs[0].Mute && s.Snapshot.Muted, "음량 · 음소거: 뒤이은 장면(퇴근)의 음소거를 풀지 않음");
            }
            {
                // 음소거를 기다리는 음량이 있어도 밝기는 그대로 씀
                var f = TwoMonitors(); var s = Make(f);
                s.SetLevel(1, 20); s.ToggleMute(); s.SetLevel(4, 60); s.SetLevel(2, 30);
                s.RunQueued();
                Check(f.Mons[1].Bright == 20 && f.Mons[2].Bright == 30 && f.Outs[0].Volume == 60 && !f.Outs[0].Mute, "음량 · 음소거: 섞인 밝기 요청도 모두 반영");
            }
            {
                // 음소거가 먼저 쓰는 음량이 실패해도 화면은 실제 값으로
                var f = TwoMonitors(); var s = Make(f);
                f.FailVolume = true;
                s.SetLevel(4, 40); s.ToggleMute();
                s.RunQueued();
                Check(s.Snapshot.Volume == 50 && Said("음량 — 응답이 없어요") && f.Outs[0].Mute && s.Snapshot.Muted, "음량 · 음소거: 음량 쓰기가 실패하면 알리고 실제 값으로 돌아감");
            }
            {
                // 쓰기가 실패하는 도중에 같은 값을 다시 고름 (CodeRabbit #24)
                var f = TwoMonitors(); var s = Make(f);
                f.Mons[1].FailWrite = true;
                f.Mons[1].OnWrite = delegate { s.SetLevel(1, 60); f.Mons[1].OnWrite = delegate { f.Mons[1].FailWrite = false; }; };
                s.SetLevel(1, 60);
                s.RunQueued();
                Check(f.Mons[1].Bright == 60 && s.Snapshot.Brights[1] == 60, "밝기: 실패하는 도중에 같은 값을 다시 골라도 다시 씀");
            }
            {
                var f = TwoMonitors(); var s = Make(f);
                f.FailVolume = true;
                f.OnVolume = delegate { s.SetLevel(4, 60); f.OnVolume = delegate { f.FailVolume = false; }; };
                s.SetLevel(4, 60);
                s.RunQueued();
                Check(f.Outs[0].Volume == 60 && s.Snapshot.Volume == 60, "음량: 실패하는 도중에 같은 값을 다시 골라도 다시 씀");
            }
            {
                var f = TwoMonitors(); var s = Make(f);
                s.SetLevel(1, 50); s.RunQueued();
                Check(!f.Log.Any(l => l.StartsWith("bright")), "밝기: 이미 그 값이면 모니터에 명령을 보내지 않음");
            }

            // ---------------- 출력 장치 · 예외 ----------------
            {
                var f = TwoMonitors(); var s = Make(f);
                s.SetOutput("spk", "노트북"); s.RunQueued();
                Check(f.Default == "spk" && s.Snapshot.Outputs.Any(o => o.Id == "spk" && o.IsDefault) && !s.Snapshot.Busy, "출력: 바꾸고 새로 읽음 · 잠금 풀림");
            }
            {
                var f = TwoMonitors(); var s = Make(f);
                f.ThrowOnOutput = true;
                s.SetOutput("spk", "노트북"); s.RunQueued();
                Check(!s.Snapshot.Busy && Said("문제가 생겼어요"), "예외: 명령이 예외를 내도 잠금이 풀리고 알림");
                Check(s.TogglePower(1), "예외: 그 뒤에도 명령을 받음");
                s.RunQueued();
            }

            // ---------------- 작업 시작 (교차검증 4번) ----------------
            {
                var f = TwoMonitors();
                f.Mons[1].Power = 4; f.Mons[2].Power = 4;   // 퇴근 뒤 대기
                f.Outs[0].Mute = true;                      // 퇴근 때 음소거한 HDMI
                f.Default = "spk";                          // 모니터가 대기인 동안 Windows 가 노트북 스피커로 넘어감
                var s = Make(f);
                var saved = new SceneState { OutputId = "hdmi", OutputName = "HDMI", Volume = 40, Muted = false };
                saved.Powers[1] = 1; saved.Powers[2] = 1;
                SceneResult res = null;
                Check(s.RunScene(delegate (IDevices d) { return SceneControl.Start(d, saved, delegate (string t) { }); }, delegate (SceneResult r) { res = r; }, false), "작업 시작: 받아들임");
                Check(s.Snapshot.Scene && !s.SetLevel(1, 10), "작업 시작: 도는 동안 화면 잠금");
                s.RunQueued();
                int o = Index(f, "output hdmi"), v = Index(f, "volume hdmi 40"), m = Index(f, "mute hdmi 0");
                Check(o >= 0 && v > o && m > o, "작업 시작: 출력(HDMI)을 먼저 바꾸고 그 장치에 음량 · 음소거");
                Check(!f.Outs[0].Mute && f.Outs[0].Volume == 40 && !f.Log.Any(l => l.StartsWith("volume spk") || l.StartsWith("mute spk")), "작업 시작: HDMI 음소거가 풀리고 노트북 스피커는 그대로");
                Check(f.Mons[1].Power == 1 && f.Mons[2].Power == 1 && res != null && res.Problems.Count == 0, "작업 시작: 모니터 켜짐 · 문제 0건");
                Check(!s.Snapshot.Scene, "작업 시작: 끝나면 잠금 풀림");
            }
            {
                var f = TwoMonitors(); f.Outs.RemoveAt(0); f.Default = "spk"; f.Outs[0].Mute = true; var s = Make(f);
                var saved = new SceneState { OutputId = "hdmi", OutputName = "HDMI", Volume = 40, Muted = false };
                SceneResult res = null;
                s.RunScene(delegate (IDevices d) { return SceneControl.Start(d, saved, delegate (string t) { }); }, delegate (SceneResult r) { res = r; }, false);
                s.RunQueued();
                Check(res != null && res.Problems.Any(p => p.Contains("찾지 못했어요")), "작업 시작: 저장한 출력이 없으면 문제로 알림");
                Check(!f.Log.Any(l => l.StartsWith("volume")) && Index(f, "mute spk 0") >= 0, "작업 시작: 그때는 음량은 그대로 · 음소거만 풀기");
            }

            {
                // 기본 출력이 일부만 바뀜 (CodeRabbit #23): 멀티미디어 기준으로는 저장한 출력이지만 결과는 실패
                var f = TwoMonitors(); f.Default = "spk"; f.Outs[0].Mute = true; var s = Make(f);
                f.PartialOutput = true;
                var saved = new SceneState { OutputId = "hdmi", OutputName = "HDMI", Volume = 40, Muted = false };
                SceneResult res = null;
                s.RunScene(delegate (IDevices d) { return SceneControl.Start(d, saved, delegate (string t) { }); }, delegate (SceneResult r) { res = r; }, false);
                s.RunQueued();
                Check(res != null && res.Problems.Any(p => p.Contains("일부만")) && !res.Done.Any(d => d.StartsWith("출력 ")), "작업 시작: 출력이 일부만 바뀌면 성공이 아니라 문제로 알림");
                Check(Index(f, "volume hdmi 40") >= 0 && !f.Outs[0].Mute, "작업 시작: 그때도 음량 · 음소거는 저장한 출력에 되돌림");
            }
            {
                // 출력 목록을 읽다 예외 (CodeRabbit #23)
                var f = TwoMonitors(); f.Outs[0].Mute = true; var s = Make(f);
                f.ThrowOnList = true;
                var saved = new SceneState { OutputId = "hdmi", OutputName = "HDMI", Volume = 40, Muted = false };
                SceneResult res = null;
                s.RunScene(delegate (IDevices d) { return SceneControl.Start(d, saved, delegate (string t) { }); }, delegate (SceneResult r) { res = r; }, false);
                s.RunQueued();
                Check(!f.Outs[0].Mute, "작업 시작: 출력 목록 예외가 나도 음소거는 풂");
                Check(res != null && res.Problems.Count > 0 && !f.Log.Any(l => l.StartsWith("volume")) && !s.Snapshot.Scene, "작업 시작: 그때는 문제로 알리고 음량은 그대로 · 잠금 풀림");
            }

            // ---------------- 바깥에서 바뀐 것 따라가기 (V_3.1) ----------------
            {
                var f = TwoMonitors(); var s = Make(f);
                s.Watch(); s.RunQueued();
                int powers = f.PowerReads; messages.Clear();
                f.OutsideVolume("hdmi", 23, true); s.RunQueued();
                Check(s.Snapshot.Volume == 23 && s.Snapshot.Muted, "알림: Windows 에서 바꾼 음량 · 음소거가 화면 값에");
                Check(f.Log.Count == 0 && f.PowerReads == powers && messages.Count == 0, "알림: 아무것도 쓰지 않고 모니터(DDC)도 읽지 않고 글도 띄우지 않음");
                int version = s.Snapshot.Version;
                f.OutsideVolume("hdmi", 23, true); s.RunQueued();
                Check(s.Snapshot.Version == version, "알림: 값이 그대로면 다시 그리지 않음");

                int reads = f.VolumeReads;
                for (int v = 24; v <= 40; v++) f.OutsideVolume("hdmi", v, false);
                s.RunQueued();
                Check(f.VolumeReads == reads + 1 && s.Snapshot.Volume == 40, "알림: 음량 키를 누르고 있어도 한 번만 읽고 마지막 값");
            }
            {
                // 화면에서 막 고른 음량이 아직 쓰이지 않았을 때 바깥 알림이 먼저 처리됨
                var f = TwoMonitors(); var s = Make(f);
                s.Watch(); s.RunQueued();
                f.OutsideVolume("hdmi", 10, false);
                s.SetLevel(4, 60);
                var seen = new List<int>();
                s.Changed += delegate { seen.Add(s.Snapshot.Volume); };
                s.RunQueued();
                Check(seen.All(v => v == 60) && f.Outs[0].Volume == 60, "알림: 막 고른 음량을 옛 값으로 덮지 않음");
            }
            {
                // 읽기 → 음량 → 음소거: 음소거 명령이 가져간 음량도 지킨다 (CodeRabbit #24)
                var f = TwoMonitors(); var s = Make(f);
                s.Refresh(); s.SetLevel(4, 60); s.ToggleMute();
                var seen = new List<int>();
                s.Changed += delegate { seen.Add(s.Snapshot.Volume); };
                s.RunQueued();
                Check(seen.Count > 0 && seen.All(v => v == 60), "음량 → 음소거: 그 사이 다시 읽어도 화면 음량이 옛 값으로 돌아가지 않음");
                Check(f.Outs[0].Volume == 60 && f.Outs[0].Mute && s.Snapshot.Muted, "음량 → 음소거: 음량 60 · 음소거로 끝남");
            }
            {
                var f = TwoMonitors(); var s = Make(f);
                s.Watch(); s.RunQueued();
                f.ThrowOnVolume = true;
                s.SetLevel(4, 60); s.ToggleMute(); s.RunQueued();
                f.ThrowOnVolume = false;
                f.OutsideVolume("hdmi", 33, false); s.RunQueued();
                Check(s.Snapshot.Volume == 33, "알림: 음소거 명령이 예외로 끝난 뒤에도 음량을 계속 따라감");
            }
            {
                var f = TwoMonitors(); var s = Make(f);
                s.Watch(); s.RunQueued();
                f.OutsideOutput("spk"); s.RunQueued();
                Check(s.Snapshot.Volume == 30 && s.Snapshot.Outputs.Single(o => o.IsDefault).Id == "spk", "알림: 기본 출력이 바뀌면 새 출력의 음량 · 목록");
                f.OutsideVolume("spk", 77, false); s.RunQueued();
                Check(s.Snapshot.Volume == 77, "알림: 바뀐 뒤에는 새 출력의 음량을 들음");
                f.OutsideVolume("hdmi", 5, true); s.RunQueued();
                Check(s.Snapshot.Volume == 77 && !s.Snapshot.Muted, "알림: 기본이 아닌 출력의 변경은 무시");
                f.Outs.RemoveAt(1); f.OutsideOutput("hdmi"); s.RunQueued();
                Check(s.Snapshot.Outputs.Count == 1 && s.Snapshot.Volume == 5 && s.Snapshot.Muted, "알림: 출력 장치가 빠지면 목록에서도 빠짐");
            }
            {
                // 출력이 바뀌는 순간 음량을 읽지 못해도 화면이 '음량 없음' 으로 깜빡이지 않는다
                var f = TwoMonitors(); var s = Make(f);
                s.Watch(); s.RunQueued();
                f.Default = "none"; f.OutsideVolume("hdmi", 12, false); s.RunQueued();
                Check(s.Snapshot.Volume == 50, "알림: 음량을 읽지 못하면 화면 값을 그대로 둠");
            }
            // ---- 출력이 바뀌는 순간의 실패 (CodeRabbit #25) ----
            {
                var f = TwoMonitors(); var s = Make(f); s.SoundRetryMs = 20;
                s.Watch(); s.RunQueued();
                f.FailFollows = 2;
                f.OutsideOutput("spk"); s.RunQueued();
                Check(f.Heard == null && s.Snapshot.Volume == 30, "듣기 실패: 읽기는 됐지만 새 출력을 듣지 못한 상태");
                Check(Until(s, delegate { return f.Heard == "spk"; }), "듣기 실패: 조금 뒤 다시 시도해 새 출력을 들음");
                f.OutsideVolume("spk", 66, false); s.RunQueued();
                Check(s.Snapshot.Volume == 66, "듣기 실패: 그 뒤로 음량을 따라감");
            }
            {
                var f = TwoMonitors(); f.Outs[0].Mute = true; var s = Make(f); s.SoundRetryMs = 20;
                s.Watch(); s.RunQueued();
                f.FailReads = 2;
                f.OutsideOutput("spk"); s.RunQueued();
                Check(s.Snapshot.Volume == 50 && s.Snapshot.Muted, "읽기 실패: 음량 · 음소거를 '없음' 으로 바꾸지 않고 그대로 둠");
                Check(s.Snapshot.Outputs.Single(o => o.IsDefault).Id == "spk", "읽기 실패: 읽은 출력 목록은 반영");
                Check(Until(s, delegate { return s.Snapshot.Volume == 30 && !s.Snapshot.Muted; }), "읽기 실패: 조금 뒤 새 출력의 값");
            }
            {
                var f = TwoMonitors(); f.Outs[0].Mute = true; var s = Make(f); s.SoundRetryMs = 20;
                f.FailMuteRead = true; f.Outs[0].Volume = 45;
                s.Refresh(); s.RunQueued();
                Check(s.Snapshot.Muted, "읽기 실패: 음소거만 못 읽어도 '풀림' 으로 바꾸지 않음 (새로 고침)");
                f.FailMuteRead = false; f.ThrowOnList = true;
                s.Refresh(); s.RunQueued();
                Check(s.Snapshot.Outputs.Count == 2 && s.Snapshot.Volume == 45, "읽기 실패: 목록만 못 읽으면 목록을 비우지 않고 음량은 반영");
            }
            {
                // 소리 서비스가 아예 멈춤: 정해진 횟수만 시도하고 '모름' 으로 표시, 살아난 뒤 F5 로 돌아온다
                var f = TwoMonitors(); var s = Make(f); s.SoundRetryMs = 5;
                s.Watch(); s.RunQueued();
                f.FailReads = int.MaxValue; f.ThrowOnList = true; f.FailFollows = int.MaxValue;
                int reads = f.VolumeReads;
                f.OutputsNote();
                Check(Until(s, delegate { return s.Snapshot.Volume == -1 && s.Snapshot.Outputs.Count == 0; }), "계속 실패: 다시 시도를 다 쓰면 '모름' 으로 표시");
                System.Threading.Thread.Sleep(100); s.RunQueued();
                Check(f.VolumeReads - reads == 1 + DeviceService.MaxSoundTries, "계속 실패: 처음 한 번 + 정해진 횟수만 읽음");
                f.FailReads = 0; f.ThrowOnList = false; f.FailFollows = 0;
                s.Refresh(); s.RunQueued();
                Check(f.Heard == "hdmi" && s.Snapshot.Volume == 50 && s.Snapshot.Outputs.Count == 2, "계속 실패: 살아난 뒤 새로 고치면 값도 알림도 돌아옴");
            }
            {
                // 출력 장치가 정말 하나도 없음 → 실패가 아니라 맞는 값
                var f = TwoMonitors(); var s = Make(f); s.SoundRetryMs = 5;
                s.Watch(); s.RunQueued();
                f.Outs.Clear(); f.OutsideOutput(""); s.RunQueued();
                int reads = f.VolumeReads;
                System.Threading.Thread.Sleep(60); s.RunQueued();
                Check(s.Snapshot.Volume == -1 && s.Snapshot.Outputs.Count == 0 && f.VolumeReads == reads, "출력 없음: 바로 '없음' 으로 표시하고 다시 시도하지 않음");
            }
            {
                var f = TwoMonitors(); var s = Make(f); s.SoundRetryMs = 20; s.AgainMs = 60000;
                s.Watch(); s.RunQueued();
                f.FailWatches = 2;
                s.Resumed(); s.RunQueued();
                Check(Until(s, delegate { return f.Watches == 2 && f.Heard == "hdmi"; }), "절전 복귀: 알림 등록이 실패해도 다시 시도해 들음");
                s.Dispose();
            }
            {
                // 끝낸 뒤에는 타이머를 만들지 않는다
                var f = TwoMonitors(); var s = Make(f);
                s.Dispose();
                s.RefreshLater(10); s.DisplaysChanged(); f.FailReads = 1; s.Refresh();
                bool none = new[] { "later", "settle", "soundTimer" }.All(name => typeof(DeviceService).GetField(name, BindingFlags.NonPublic | BindingFlags.Instance).GetValue(s) == null);
                Check(none, "끝내기: 끝낸 뒤에는 타이머를 새로 만들지 않음");
            }
            {
                // 화면 구성 알림이 잇달아 옴 → 잠잠해진 뒤 한 번, 조금 뒤 한 번 더
                var f = TwoMonitors(); var s = Make(f);
                s.SettleMs = 400; s.AgainMs = 900;
                f.Mons.Remove(2);
                int before = f.PowerReads;
                s.DisplaysChanged();
                System.Threading.Thread.Sleep(250);
                s.DisplaysChanged(); s.DisplaysChanged();
                System.Threading.Thread.Sleep(250);   // 첫 알림에서 500ms, 마지막 알림에서 250ms
                Check(s.RunQueued() == 0, "화면 구성: 알림이 이어지는 동안에는 읽지 않고 기다림");
                System.Threading.Thread.Sleep(350);
                Check(s.RunQueued() == 1 && !s.Snapshot.Sides.ContainsKey(2) && f.PowerReads == before + 1, "화면 구성: 여러 번 알려도 한 번 읽음 · 빠진 모니터 반영");
                System.Threading.Thread.Sleep(900);
                Check(s.RunQueued() == 1 && f.Log.Count == 0, "화면 구성: 조금 뒤 한 번 더 읽고, 아무것도 쓰지 않음");
                s.DisplaysChanged(); s.Dispose();
                System.Threading.Thread.Sleep(550);
                Check(s.RunQueued() == 0, "화면 구성: 끝낸 뒤에는 읽지 않음");
            }
            {
                var f = TwoMonitors(); var s = Make(f);
                s.AgainMs = 100;
                s.Watch(); s.RunQueued();
                f.StopWatching(); f.Default = "spk"; f.Mons[1].Power = 4;   // 자는 동안 알림이 끊기고 출력 · 전원이 바뀜
                s.Resumed(); s.RunQueued();
                Check(f.Watches == 2 && f.Heard == "spk" && s.Snapshot.Volume == 30 && s.Snapshot.Powers[1] == 4, "절전 복귀: 알림을 다시 듣고 모두 새로 읽음");
                Check(f.Log.Count == 0, "절전 복귀: 아무것도 쓰지 않음");
                s.Dispose();
            }
            {
                // 실제 작업 스레드: 끝낼 때 알림을 끊는다
                var f = TwoMonitors();
                var s = new DeviceService(f, delegate (Action a) { a(); }, true);
                s.Watch(); s.Refresh();
                s.Dispose();
                Check(f.Watches == 1 && f.VolumeNote == null && f.Heard == null, "끝내기: 작업 스레드가 소리 알림을 끊음");
            }

            // ---------------- 음량을 쓰지 못하면 음소거를 풀지 않는다 (V_3.4) ----------------
            {
                var f = TwoMonitors(); f.Outs[0].Mute = true; var s = Make(f);
                f.FailVolume = true;
                s.SetLevel(4, 90); s.RunQueued();
                Check(f.Outs[0].Mute && s.Snapshot.Muted && s.Snapshot.Volume == 50, "음량 실패: 음소거를 풀지 않고 화면도 실제 값으로");
            }
            {
                var f = TwoMonitors(); f.Outs[0].Mute = true; var s = Make(f);
                f.FailVolume = true;
                s.SetLevel(4, 90); s.ToggleMute(); s.RunQueued();
                Check(f.Outs[0].Mute && s.Snapshot.Muted, "음량 실패 → 음소거: 거꾸로 풀지 않고 음소거로 끝남");
            }
            {
                var f = TwoMonitors(); f.Outs[0].Mute = true; var s = Make(f);
                f.FailMuteWrite = true;
                s.SetLevel(4, 60); s.RunQueued();
                Check(s.Snapshot.Muted && s.Snapshot.Volume == 60 && Said("응답이 없어요"), "음량: 음소거를 풀지 못했으면 화면에 음소거로 남기고 알림");
            }

            // ---------------- 소리를 잠깐 읽지 못할 때 (V_3.4, #25) ----------------
            {
                var f = TwoMonitors(); f.Default = "spk"; f.Outs[0].Mute = true;
                f.ThrowLists = 2;
                var r = SceneControl.Start(f, new SceneState { Volume = 40, OutputId = "hdmi", OutputName = "HDMI" }, delegate (string x) { });
                Check(f.Default == "hdmi" && f.Outs[0].Volume == 40 && !f.Outs[0].Mute && !r.Problems.Any(p => p.Contains("출력")), "작업 시작: 출력 목록을 잠깐 못 읽어도 다시 읽어 되돌림");
            }

            {
                // 다시 시도를 다 쓴 뒤 직접 새로 고치면 다시 시도도 새로 (CodeRabbit #25)
                var f = TwoMonitors(); var s = Make(f); s.SoundRetryMs = 5;
                s.Watch(); s.RunQueued();
                f.FailReads = int.MaxValue; f.ThrowOnList = true; f.FailFollows = int.MaxValue;
                f.OutputsNote();
                Until(s, delegate { return s.Snapshot.Volume == -1; });
                System.Threading.Thread.Sleep(50); s.RunQueued();
                f.FailReads = 2; f.ThrowOnList = false; f.FailFollows = 0;   // 살아나는 중: 두 번은 더 실패
                s.RefreshByUser();
                Check(Until(s, delegate { return s.Snapshot.Volume == 50; }), "계속 실패 뒤 F5: 한 번에 안 돼도 다시 시도해 돌아옴");
            }
            {
                Check(AudioControl.HasDefault(0) && !AudioControl.HasDefault(unchecked((int)0x80070490)), "기본 출력: 있음 · 정말 없음을 구분");
                bool threw = false;
                try { AudioControl.HasDefault(unchecked((int)0x88890004)); } catch { threw = true; }   // AUDCLNT_E_DEVICE_INVALIDATED
                Check(threw, "기본 출력: 조회 실패는 '없음' 이 아니라 실패");
            }

            // ---------------- 직접 바꾼 밝기 기억 (V_3.4) ----------------
            {
                string stored = null;
                Func<HeldLevels> open = delegate { return new HeldLevels(delegate { return stored; }, delegate (string x) { stored = x; }); };
                var day = new DateTime(2027, 1, 1, 7, 0, 0); var evening = new DateTime(2027, 1, 1, 18, 0, 0);
                var h = open(); h.Enter(day);
                Check(!h.Contains(3), "직접 밝기: 처음에는 없음");
                h.Add(3, day); h.Add(1, day);
                h = open(); h.Enter(day);
                Check(h.Contains(3) && h.Contains(1) && !h.Contains(2), "직접 밝기: 같은 시간대에 다시 켜도 이어짐");
                h.Enter(evening);
                Check(!h.Contains(3) && !h.Contains(1), "직접 밝기: 시간대가 바뀌면 다시 자동으로");
                h = open(); h.Enter(evening);
                Check(!h.Contains(3), "직접 밝기: 바뀐 뒤 다시 켜도 되살아나지 않음");
                h.Add(3, evening);
                h = open(); h.Enter(day.AddDays(1));
                Check(!h.Contains(3), "직접 밝기: 꺼져 있는 동안 시간대가 지났으면 버림");
                h = open(); h.Add(2, day); h.Enter(day);
                Check(h.Contains(2), "직접 밝기: 켠 직후 첫 주기 전에 바꿔도 지워지지 않음 (6번)");
                h.Clear(); h = open(); h.Enter(day);
                Check(!h.Contains(2), "직접 밝기: 일정을 바꾸면 처음부터");
                stored = "202701010700=3,9,x,"; h = open(); h.Enter(day);
                Check(h.Contains(3) && !h.Contains(9), "직접 밝기: 저장값이 이상해도 아는 대상만");
            }

            // ---------------- 배터리 충전 한도 (V_3.3) ----------------
            {
                var c = new FakeCharge();
                Check(ChargeLimit.Apply(c, 80) == ChargeResult.Ok && c.Value == ChargeLimit.CareValue && c.Writes.Count == 1, "충전: 100 → 80 은 켜기를 한 번 쓰고 확인");
                Check(ChargeLimit.Apply(c, 80) == ChargeResult.Ok && c.Writes.Count == 1, "충전: 이미 80 이면 쓰지 않음");
                Check(ChargeLimit.Apply(c, 100) == ChargeResult.Ok && c.Value == ChargeLimit.FullValue && c.Writes.Count == 2, "충전: 80 → 100 은 끄기를 씀");
                Check(ChargeLimit.Apply(c, 60) == ChargeResult.Failed && c.Writes.Count == 2, "충전: 80 · 100 이 아닌 값은 쓰지 않음");
            }
            {
                var c = new FakeCharge { SlowReads = 3 };
                Check(ChargeLimit.Apply(c, 80) == ChargeResult.Ok && c.Writes.Count == 1, "충전: 새 값이 늦게 읽혀도 다시 쓰지 않고 기다림");
                c = new FakeCharge { Ignore = true };
                Check(ChargeLimit.Apply(c, 80) == ChargeResult.NoAnswer, "충전: 받았다고 했지만 값이 그대로면 성공으로 보지 않음");
                c = new FakeCharge { Refuse = true };
                Check(ChargeLimit.Apply(c, 80) == ChargeResult.Failed, "충전: BIOS 가 거절하면 실패");
            }
            {
                var c = new FakeCharge { Missing = true };
                Check(ChargeLimit.Apply(c, 80) == ChargeResult.NotSupported && c.Writes.Count == 0, "충전: 항목이 없는 PC 는 쓰지 않음");
                c = new FakeCharge { Options = new[] { "Let HP manage my battery charging", "Maximize my battery health" } };
                Check(ChargeLimit.Apply(c, 80) == ChargeResult.NotSupported && c.Writes.Count == 0, "충전: 선택지가 다른 기종은 추측해 쓰지 않음");
                c = new FakeCharge { Locked = true };
                Check(ChargeLimit.Apply(c, 80) == ChargeResult.Password && c.Writes.Count == 0, "충전: BIOS 암호가 있으면 쓰지 않음");
                c = new FakeCharge { ReadOnly = true };
                Check(ChargeLimit.Apply(c, 80) == ChargeResult.Failed && c.Writes.Count == 0, "충전: 읽기 전용이면 쓰지 않음");
            }

            {
                // 관리자 쪽이 1분 넘게 걸려도 끝난 것으로 치지 않는다 (Codex #27)
                var waits = new List<int>(); int slow = 0; bool done = false;
                ChargeResult r = ChargeLimit.WaitForResult(
                    delegate (int ms) { waits.Add(ms); done = ms < 0; return done; },
                    delegate { return done ? 0 : 99; }, delegate { slow++; });
                Check(r == ChargeResult.Ok && slow == 1 && waits.Count == 2 && waits[1] == System.Threading.Timeout.Infinite, "충전: 1분이 지나면 한 번 알리고 끝까지 기다려 진짜 결과를 받음");
                slow = 0;
                r = ChargeLimit.WaitForResult(delegate (int ms) { return true; }, delegate { return (int)ChargeResult.Password; }, delegate { slow++; });
                Check(r == ChargeResult.Password && slow == 0, "충전: 제때 끝나면 알리지 않고 결과를 그대로 받음");
                r = ChargeLimit.WaitForResult(delegate (int ms) { return true; }, delegate { return -1073741510; }, null);
                Check(r == ChargeResult.Failed, "충전: 도중에 꺼진 관리자 쪽은 실패");
            }
            {
                // 앞의 변경이 도는 동안에는 겹쳐 쓰지 않는다. Mutex 는 스레드마다 가지므로 다른 스레드에서 두 번째를 부른다.
                string name = @"Local\Kkambbagi.Test." + Guid.NewGuid().ToString("N");
                int ran = 0; ChargeResult second = ChargeResult.Ok;
                ChargeResult first = ChargeLimit.Exclusive(name, delegate
                {
                    var t = new System.Threading.Thread(delegate () { second = ChargeLimit.Exclusive(name, delegate { ran++; return ChargeResult.Ok; }); });
                    t.Start(); t.Join();
                    return ChargeResult.Ok;
                });
                Check(first == ChargeResult.Ok && second == ChargeResult.Busy && ran == 0, "충전: 앞의 변경이 끝나기 전 두 번째는 쓰지 않고 거절");
                try { ChargeLimit.Exclusive(name, delegate { throw new InvalidOperationException(); }); } catch (InvalidOperationException) { }
                var after = new System.Threading.Thread(delegate () { second = ChargeLimit.Exclusive(name, delegate { return ChargeResult.Ok; }); });
                after.Start(); after.Join();
                Check(second == ChargeResult.Ok, "충전: 앞의 변경이 예외로 끝나도 다음 변경은 할 수 있음");
            }

            // ---------------- 퇴근 ----------------
            // 퇴근은 장면 파일을 exe 옆에 쓴다 → 실제 깜빡이 폴더에서 돌면 사용자의 저장 장면을 덮어쓰므로 건너뛴다
            if (File.Exists(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "깜빡이.exe")))
                Console.WriteLine("  건너뜀  퇴근 (깜빡이 폴더에서 실행 중)");
            else
            {
                var f = TwoMonitors(); var s = Make(f);
                SceneResult res = null;
                s.RunScene(delegate (IDevices d) { return SceneControl.Leave(d, true, delegate (string t) { }); }, delegate (SceneResult r) { res = r; }, false);
                s.RunQueued();
                int p1 = Index(f, "power 1 04"), p2 = Index(f, "power 2 04"), mu = Index(f, "mute hdmi 1"), h = Index(f, "hibernate");
                Check(p1 >= 0 && p2 >= 0 && mu > Math.Max(p1, p2) && h > mu, "퇴근: 저장 → 모니터 대기(04) → 음소거 → 최대 절전 순서");
                Check(res != null && res.Saved && res.Hibernated, "퇴근: 저장했고 절전에서 돌아옴");
                NeverStandby05(f, "퇴근");
                try { File.Delete(SceneControl.SavePath); } catch { }
            }
            if (!File.Exists(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "깜빡이.exe")))
            {
                // 저장하지 못하면 예전 저장을 쓰지 않는다 (V_3.4, 교차검증 3번). 읽기 전용 = 읽기만 되고 쓰기 · 지우기가 모두 실패
                Action<string> quiet = delegate (string x) { };
                var f = TwoMonitors(); f.Outs[0].Volume = 11;
                SceneControl.Leave(f, false, quiet);
                Check(SceneControl.Load() != null && SceneControl.Load().Volume == 11, "저장: 퇴근하면 지금 설정을 저장");
                File.SetAttributes(SceneControl.SavePath, FileAttributes.ReadOnly);
                f = TwoMonitors(); f.Outs[0].Volume = 77;
                var r = SceneControl.Leave(f, false, quiet);
                Check(!r.Saved && r.Problems.Any(p => p.Contains("저장하지 못했어요")) && f.Mons[1].Power == 4 && f.Outs[0].Mute, "저장 실패: 알리고 퇴근은 끝까지 함");
                Check(SceneControl.Load() == null, "저장 실패: 예전 저장으로 되돌리지 않음");
                Check(Directory.GetFiles(AppDomain.CurrentDomain.BaseDirectory, "*.tmp").Length == 0, "저장 실패: 임시 파일이 남지 않음");
                File.SetAttributes(SceneControl.SavePath, FileAttributes.Normal);
                r = SceneControl.Leave(f, false, quiet);   // 이미 모두 꺼짐 · 음소거인 채로 한 번 더
                Check(SceneControl.Load() == null, "저장 실패 뒤 한 번 더 퇴근: '모두 꺼짐' 을 저장하지 않음");
                r = SceneControl.Start(f, quiet);
                Check(f.Mons[1].Power == 1 && f.Mons[2].Power == 1 && !f.Outs[0].Mute, "저장 실패 뒤 작업 시작: 모니터를 모두 켜고 음소거를 풂");
                f.Outs[0].Volume = 33;
                r = SceneControl.Leave(f, false, quiet);
                Check(r.Saved && SceneControl.Load() != null && SceneControl.Load().Volume == 33, "저장 실패 뒤 다시 저장되면 새 저장을 씀");
                Check(Directory.GetFiles(AppDomain.CurrentDomain.BaseDirectory, "*.tmp").Length == 0, "저장: 임시 파일이 남지 않음");
                try { File.Delete(SceneControl.SavePath); } catch { }
            }

            Console.WriteLine();
            Console.WriteLine("통과 " + passed + " · 실패 " + failed);
            return failed == 0 ? 0 : 1;
        }
    }
}
