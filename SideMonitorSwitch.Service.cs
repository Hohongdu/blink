// 깜빡이 장치 서비스 (V_3.0)
//   장치 읽기 · 쓰기를 모두 작업 스레드 하나에서 차례로 한다 (명령 대기열). DDC · Core Audio 명령이 겹치지 않는다.
//   화면은 서비스가 내놓는 스냅숏(DeviceSnapshot)만 읽고, 바꾸고 싶은 것은 명령으로 보낸다.
//   - 전원 · 음소거 뒤집기와 장면은 실행하는 순간 장치를 새로 읽고 정한다 (화면에 남은 값으로 정하지 않음).
//   - 밝기 · 음량은 대상마다 '보낼 값' 하나만 둔다: 끌면서 여러 번 보내도 마지막 값만 쓰고, 한 대상이 실패해도 다른 대상은 계속 쓴다.
//   - 바깥에서 바뀐 것(음량 · 기본 출력 · 화면 연결 · 절전 복귀)은 알림을 받으면 '다시 읽기' 를 줄 세운다 (V_3.1).
//     알림에 실려 온 값은 쓰지 않는다: 화면에서 방금 고른 값보다 옛것일 수 있어, 차례가 왔을 때 장치를 읽는다.
//   - 색은 다루지 않는다: 알림은 Tone 으로만 넘기고 화면이 Theme 에서 색을 고른다.
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Threading;

namespace SideMonitorSwitch
{
    enum Tone { Dim, Ok, Text, Warn, Sound, Light }

    // 장치 상태 한 장. 서비스가 새로 만들어 내놓을 뿐, 내놓은 뒤에는 아무도 고치지 않는다 (읽기 전용으로 쓴다).
    sealed class DeviceSnapshot
    {
        public bool Loaded;                     // 한 번이라도 다 읽었는가
        public List<SideMonitor> All = new List<SideMonitor>();                       // 연결된 모니터 전부 (새 모니터 알림용)
        public Dictionary<int, SideMonitor> Sides = new Dictionary<int, SideMonitor>(); // 1 왼쪽, 2 오른쪽
        public Dictionary<int, int> Powers = new Dictionary<int, int>();               // 1 · 2
        public Dictionary<int, int> Brights = new Dictionary<int, int>();              // 1 왼쪽, 2 오른쪽, 3 노트북
        public int Volume = -1;
        public bool Muted;
        public List<AudioDevice> Outputs = new List<AudioDevice>();
        public bool Busy;       // 한 번에 하나만 하는 일(전원 · 출력 바꾸기 · 최대 절전) 중
        public int BusyKey;     // 그 일의 타일: 1 · 2 전원, 4 소리 (0 = 없음)
        public bool Scene;      // 퇴근 · 작업 시작 중
        public int Version;

        public static readonly DeviceSnapshot Empty = new DeviceSnapshot();

        // 다음 스냅숏의 바탕. Powers · Brights 는 고쳐 쓰므로 복사하고, All · Sides · Outputs 는 새로 읽을 때 통째로 바꿀 뿐
        // 고쳐 쓰지 않으므로 같은 목록을 나눠 쓴다 (화면은 이 참조가 바뀌었을 때만 출력 장치를 다시 정렬한다)
        public DeviceSnapshot Copy()
        {
            return new DeviceSnapshot
            {
                Loaded = Loaded, All = All, Sides = Sides,
                Powers = new Dictionary<int, int>(Powers), Brights = new Dictionary<int, int>(Brights),
                Volume = Volume, Muted = Muted, Outputs = Outputs,
                Busy = Busy, BusyKey = BusyKey, Scene = Scene, Version = Version
            };
        }

        // 밝기 · 음량 대상 값 (4 = 음량). 없으면 -1
        public int Level(int key)
        {
            if (key == 4) return Volume;
            int v;
            return Brights.TryGetValue(key, out v) ? v : -1;
        }
    }

    sealed class DeviceService : IDisposable
    {
        readonly IDevices dev;
        readonly Action<Action> post;     // 알림을 화면 스레드로 넘기는 방법
        readonly BlockingCollection<Action> queue = new BlockingCollection<Action>();
        readonly object gate = new object();

        DeviceSnapshot snap = DeviceSnapshot.Empty;
        // 밝기 · 음량: 대상(1 · 2 · 3 · 4)마다 보낼 값 / 이미 쓴 값 / 아직 처리하지 않은 요청이 있는가.
        // 값이 다른지로 '요청이 있음' 을 정하면 같은 값을 다시 고른 것을 놓친다 → 요청 표시를 따로 둔다 (CodeRabbit #24)
        readonly Dictionary<int, int> pending = new Dictionary<int, int>();
        readonly Dictionary<int, int> written = new Dictionary<int, int>();
        readonly HashSet<int> asked = new HashSet<int>();
        int mutesQueued;   // 줄 서 있는 음소거 뒤집기 수. 0 이 아니면 asked 의 음량은 그 음소거보다 나중에 온 것
        int volumesTaken;  // 음소거 명령이 asked 에서 가져가 아직 쓰지 않은 음량 수 → 그동안 읽은 옛 음량으로 화면을 덮지 않는다 (CodeRabbit #24)
        bool levelsQueued, refreshQueued, volumeQueued, outputsQueued;
        System.Threading.Timer later, settle, soundTimer;
        bool closed;                   // 끝냈으면 타이머를 새로 만들지 않는다
        bool watchWanted, watching;    // 소리 알림을 들어야 하는가 / 듣고 있는가 (작업 스레드에서만)
        int soundTries;                // 소리를 듣거나 읽지 못해 다시 시도한 횟수. 성공하거나 새 알림이 오면 0
        readonly Thread worker;

        internal int SettleMs = 1500;   // 화면 구성이 바뀐 뒤 마지막 알림부터 읽기까지
        internal int AgainMs = 5000;    // 막 켜지거나 연결된 모니터를 한 번 더 읽기까지
        internal int SoundRetryMs = 1000;
        internal const int MaxSoundTries = 5;

        public event Action Changed;                       // 스냅숏이 바뀜 (화면 스레드에서)
        public event Action<string, Tone> Message;         // 알릴 글 (화면 스레드에서)
        public event Action<List<SideMonitor>> Refreshed;  // 다 새로 읽음 (화면 스레드에서)

        // startWorker = false 면 작업 스레드 없이 RunQueued() 로 직접 돌린다 (시험용)
        public DeviceService(IDevices dev, Action<Action> post, bool startWorker)
        {
            this.dev = dev;
            this.post = post;
            if (!startWorker) return;
            worker = new Thread(Work) { IsBackground = true, Name = "깜빡이 장치" };
            worker.Start();
        }

        public DeviceSnapshot Snapshot { get { lock (gate) return snap; } }

        public void Dispose()
        {
            lock (gate)
            {
                if (later != null) { later.Dispose(); later = null; }
                if (settle != null) { settle.Dispose(); settle = null; }
                if (soundTimer != null) { soundTimer.Dispose(); soundTimer = null; }
                closed = true;   // 이미 시작된 타이머 콜백이 타이머를 또 만들지 못하게
            }
            queue.CompleteAdding();
            // 작업 스레드가 소리 알림을 끊고 끝날 시간을 잠깐 준다 (모니터 응답을 기다리는 중이면 더 붙잡지 않는다)
            if (worker != null) worker.Join(500);
        }

        void Work()
        {
            foreach (var a in queue.GetConsumingEnumerable()) Run(a);
            try { dev.StopWatching(); } catch { }
        }

        // 시험용: 쌓인 명령을 지금 스레드에서 모두 실행
        public int RunQueued()
        {
            int n = 0;
            Action a;
            while (queue.TryTake(out a)) { Run(a); n++; }
            return n;
        }

        void Run(Action a)
        {
            try { a(); }
            catch (Exception ex)
            {
                // 명령 하나가 예외를 내도 작업 스레드는 살아 있어야 한다. 잠금 표시도 풀어 준다
                // (밝기 쓰기 줄 표시가 남으면 그 뒤 SetLevel 이 영영 줄을 세우지 않는다).
                lock (gate)
                {
                    levelsQueued = false;
                    asked.Clear();
                    foreach (var k in new List<int>(pending.Keys)) { int w; if (written.TryGetValue(k, out w)) pending[k] = w; }
                }
                Update(delegate (DeviceSnapshot s) { s.Busy = false; s.BusyKey = 0; s.Scene = false; });
                Say("장치를 다루다 문제가 생겼어요: " + ex.Message, Tone.Warn);
            }
        }

        void Enqueue(Action a)
        {
            try { queue.Add(a); } catch (InvalidOperationException) { }   // 끝난 뒤(CompleteAdding)는 무시
        }

        // ---------------- 스냅숏 ----------------

        // gate 를 잡은 채로 부른다
        void Publish(DeviceSnapshot n)
        {
            n.Version = snap.Version + 1;
            snap = n;
        }

        void Update(Action<DeviceSnapshot> change)
        {
            lock (gate) { var n = snap.Copy(); change(n); Publish(n); }
            Notify();
        }

        void Notify()
        {
            var h = Changed;
            if (h != null) post(delegate { h(); });
        }

        void Say(string text, Tone tone)
        {
            var h = Message;
            if (h != null) post(delegate { h(text, tone); });
        }

        // 한 번에 하나만 하는 일을 시작할 수 있으면 잠그고 true
        bool TryLock(int key)
        {
            lock (gate)
            {
                if (snap.Busy || snap.Scene) return false;
                var n = snap.Copy(); n.Busy = true; n.BusyKey = key; Publish(n);
            }
            Notify();
            return true;
        }

        // ---------------- 새로 읽기 ----------------

        public void Refresh()
        {
            lock (gate) { if (refreshQueued) return; refreshQueued = true; }
            Enqueue(delegate { lock (gate) refreshQueued = false; ReadAll(); });
        }

        // 사용자가 직접 새로 고침(F5 · 창 열기): 소리 다시 시도를 다 썼으면 처음부터 다시 센다 (V_3.4, CodeRabbit #25)
        public void RefreshByUser()
        {
            lock (gate) if (soundTries >= MaxSoundTries) soundTries = 0;
            Refresh();
        }

        // 막 켜진 모니터는 몇 초간 응답이 없을 수 있어 조금 뒤 한 번 더 읽는다
        public void RefreshLater(int ms)
        {
            lock (gate)
            {
                if (closed) return;
                if (later != null) later.Dispose();
                later = new System.Threading.Timer(delegate { Refresh(); }, null, ms, Timeout.Infinite);
            }
        }

        // ---------------- 바깥에서 바뀐 것 따라가기 (V_3.1) ----------------

        // 소리 알림을 (처음부터 다시) 듣는다. 끝내 못 들어도(소리 서비스가 멈춤 등) 창을 열 때 · F5 로 읽는 것은 그대로라 글로 알리지 않는다.
        public void Watch()
        {
            Enqueue(delegate
            {
                watchWanted = true;
                watching = false;
                lock (gate) soundTries = 0;
                SyncSound();
            });
        }

        // 작업 스레드에서: 소리 알림을 듣고 있게 한다. 알림 등록이 끊겨 있으면 다시 등록하고, 기본 출력이 바뀌었으면 옮겨 간다.
        bool Hear()
        {
            if (!watchWanted) return true;
            try
            {
                if (!watching) { dev.WatchSound(VolumeChanged, OutputsChanged); watching = true; }
                return dev.FollowDefaultOutput();
            }
            catch { return false; }
        }

        // 작업 스레드에서: 듣고 있는지 확인하고 소리를 새로 읽는다. 먼저 듣고 읽어야 그 사이 바뀐 음량을 놓치지 않는다.
        void SyncSound()
        {
            bool heard = Hear();
            var read = ReadSound();
            Update(delegate (DeviceSnapshot s) { StoreRead(s, read); });
            AfterSound(heard && read.Ok);
        }

        // 출력이 막 바뀐 순간에는 듣기 · 읽기가 잠깐 실패할 수 있다 → 조금 뒤 다시, 몇 번까지만 (CodeRabbit #25)
        void AfterSound(bool ok)
        {
            lock (gate)
            {
                if (ok) { soundTries = 0; return; }
                if (closed || soundTries >= MaxSoundTries) return;
                soundTries++;
                if (soundTimer != null) soundTimer.Dispose();
                soundTimer = new System.Threading.Timer(delegate { Enqueue(SyncSound); }, null, SoundRetryMs, Timeout.Infinite);
            }
        }

        // 바깥에서 음량 · 음소거가 바뀜. 음량 키를 누르고 있으면 알림이 쏟아지므로 아직 읽지 않은 것이 있으면 더 세우지 않는다.
        void VolumeChanged()
        {
            lock (gate) { if (volumeQueued) return; volumeQueued = true; }
            Enqueue(delegate
            {
                lock (gate) volumeQueued = false;   // 읽기 전에 내린다 → 읽는 동안 온 알림은 한 번 더 읽는다
                int vol = -1;
                bool mute = false, ok = false;
                try { vol = dev.GetVolume(); ok = dev.TryGetMute(out mute); } catch { }
                if (vol < 0 || !ok) { AfterSound(false); return; }   // 출력이 막 바뀌는 중 → 화면 값은 두고 조금 뒤 다시
                lock (gate)
                {
                    if (snap.Volume == vol && snap.Muted == mute) return;
                    var n = snap.Copy();
                    if (!StoreSound(n, vol, mute)) return;
                    Publish(n);
                }
                Notify();
            });
        }

        // 기본 출력이 바뀌었거나 출력 장치가 생기고 사라짐
        void OutputsChanged()
        {
            lock (gate) { soundTries = 0; if (outputsQueued) return; outputsQueued = true; }
            Enqueue(delegate
            {
                lock (gate) outputsQueued = false;
                SyncSound();
            });
        }

        // 모니터를 연결 · 분리하거나 배치 · 해상도를 바꿈. 알림이 몇 번씩 잇달아 오고 막 연결된 모니터는 응답이 늦다
        // → 잠잠해지면 한 번, 조금 뒤 한 번 더 읽는다
        public void DisplaysChanged()
        {
            lock (gate)
            {
                if (closed) return;
                if (settle != null) settle.Dispose();
                settle = new System.Threading.Timer(delegate { Refresh(); RefreshLater(AgainMs); }, null, SettleMs, Timeout.Infinite);
            }
        }

        // 절전 · 최대 절전에서 돌아옴: 그 사이 출력 장치가 바뀌었을 수 있어 소리 알림도 처음부터 다시 듣는다
        public void Resumed()
        {
            Watch();
            Refresh();
            RefreshLater(AgainMs);
        }

        sealed class SoundRead
        {
            public int Volume = -1;
            public bool Muted;
            public List<AudioDevice> Outputs;   // null = 목록을 읽지 못함
            public bool LevelOk;                // 음량 · 음소거가 믿을 값인가 (기본 출력이 정말 없으면 '없음' 이 맞는 값)
            public bool Ok { get { return LevelOk && Outputs != null; } }
        }

        // 작업 스레드에서
        SoundRead ReadSound()
        {
            var r = new SoundRead();
            bool muteOk = false;
            try { r.Volume = dev.GetVolume(); muteOk = dev.TryGetMute(out r.Muted); } catch { }
            try { r.Outputs = dev.ListOutputs(); } catch { }
            bool none = r.Outputs != null && !r.Outputs.Exists(delegate (AudioDevice o) { return o.IsDefault; });
            r.LevelOk = none || (r.Volume >= 0 && muteOk);
            return r;
        }

        // 읽은 소리를 스냅숏에 담는다 (gate 를 잡은 채로). 읽지 못한 것은 화면 값을 그대로 두고, 다시 시도를 다 쓴 뒤에만 '모름' 으로 바꾼다:
        // 음량이 -1 이면 음소거 단추가 듣지 않으므로 잠깐의 실패를 바로 담지 않는다 (CodeRabbit #25)
        void StoreRead(DeviceSnapshot n, SoundRead r)
        {
            bool giveUp = soundTries >= MaxSoundTries;
            if (r.Outputs != null) n.Outputs = r.Outputs;
            else if (giveUp) n.Outputs = new List<AudioDevice>();
            if (r.LevelOk || giveUp) StoreSound(n, r.LevelOk ? r.Volume : -1, r.LevelOk && r.Muted);
        }

        // 읽은 음량 · 음소거를 스냅숏에 담는다 (gate 를 잡은 채로). 아직 쓰지 않은 음량 요청이 있으면 화면 값이 더 새롭다 → 두고 false
        bool StoreSound(DeviceSnapshot n, int vol, bool mute)
        {
            if (asked.Contains(4) || volumesTaken > 0) return false;
            n.Volume = vol;
            n.Muted = mute;
            pending[4] = written[4] = vol;
            return true;
        }

        // 작업 스레드에서
        void ReadAll()
        {
            var all = dev.EnumMonitors();
            var found = dev.SidesFrom(all);   // 처음 설정을 마쳤으면 고른 모니터, 아니면 위치로 (V_2.12)
            var pw = new Dictionary<int, int>();
            var br = new Dictionary<int, int>();
            foreach (var kv in found)
            {
                pw[kv.Key] = dev.ReadPower(kv.Value);
                br[kv.Key] = dev.ReadBrightness(kv.Value);
            }
            int laptop = dev.ReadLaptopBrightness();
            if (laptop >= 0) br[3] = laptop;

            bool heard = Hear();   // 알림이 끊겨 있었다면 새로 읽는 김에 다시 듣는다
            var sound = ReadSound();

            lock (gate)
            {
                var n = snap.Copy();
                n.Loaded = true;
                n.All = all;
                n.Sides = found;
                n.Powers = pw;
                // 밝기 · 음량을 쓰는 중인 대상은 화면 값(보낼 값)이 더 새롭다 → 그대로 둔다
                var nb = new Dictionary<int, int>();
                for (int key = 1; key <= 3; key++)
                {
                    int v;
                    if (asked.Contains(key)) { if (n.Brights.TryGetValue(key, out v)) nb[key] = v; continue; }
                    bool has = br.TryGetValue(key, out v);
                    if (has) nb[key] = v;
                    pending[key] = written[key] = has ? v : -1;
                }
                n.Brights = nb;
                StoreRead(n, sound);
                Publish(n);
            }
            AfterSound(heard && sound.Ok);
            Notify();
            var h = Refreshed;
            if (h != null) post(delegate { h(all); });
        }

        // ---------------- 밝기 · 음량 ----------------

        public static string LevelTitle(int key)
        {
            return key == 4 ? "음량" : Names.Target(key) + " 밝기";
        }

        // 화면 값은 바로 바꾸고, 장치에는 작업 스레드가 마지막 값만 쓴다. 받아들였으면 true.
        public bool SetLevel(int key, int v)
        {
            v = Math.Max(0, Math.Min(100, v));
            bool start;
            lock (gate)
            {
                if (snap.Busy || snap.Scene) return false;
                if ((key == 1 || key == 2) && !snap.Sides.ContainsKey(key)) return false;
                if (!written.ContainsKey(key)) written[key] = snap.Level(key);
                pending[key] = v;
                asked.Add(key);
                var n = snap.Copy();
                StoreLevel(n, key, v);
                Publish(n);
                start = !levelsQueued;
                levelsQueued = true;
            }
            Notify();
            if (start) Enqueue(WriteLevels);
            return true;
        }

        static void StoreLevel(DeviceSnapshot n, int key, int v)
        {
            if (key == 4) { n.Volume = v; n.Muted = false; }   // 음량을 바꾸면 음소거도 풀린다 (Windows 음량 키와 같음)
            else n.Brights[key] = v;
        }

        // 작업 스레드에서
        bool WriteLevel(int key, int v)
        {
            if (key == 4) return dev.SetVolume(v) && dev.SetMute(false);   // 음량을 못 바꿨으면 음소거를 풀지 않는다: 모르는 크기로 소리가 난다 (V_3.4)
            if (key == 3) return dev.SetLaptopBrightness(v);
            SideMonitor m;
            lock (gate) snap.Sides.TryGetValue(key, out m);
            return m != null && dev.SetBrightness(m, v);
        }

        int ReadLevel(int key)
        {
            if (key == 4) return dev.GetVolume();
            if (key == 3) return dev.ReadLaptopBrightness();
            SideMonitor m;
            lock (gate) snap.Sides.TryGetValue(key, out m);
            return m == null ? -1 : dev.ReadBrightness(m);
        }

        void WriteLevels()
        {
            var last = new Dictionary<int, int>();   // 이번에 쓴 대상 → 마지막으로 쓴 값
            var failed = new HashSet<int>();         // 한 번이라도 쓰기에 실패한 대상
            while (true)
            {
                int key = -1, want = 0;
                bool same = false;
                lock (gate)
                {
                    foreach (int k in asked)
                    {
                        if (k == 4 && mutesQueued > 0) continue;   // 줄 서 있는 음소거보다 나중에 온 음량 → ToggleMute 가 뒤집은 다음에 쓴다
                        // 실패했던 대상에 새 요청이 와 있으면 다시 쓰되, 응답하는 대상을 먼저 (응답 없는 모니터는 한 번에 1초쯤 걸린다)
                        bool retry = failed.Contains(k);
                        if (key >= 0 && retry) continue;
                        key = k;
                        if (!retry) break;
                    }
                    if (key < 0) levelsQueued = false;   // 남은 것 없음 → 다음 SetLevel 이 새로 줄을 세운다
                    else
                    {
                        asked.Remove(key);   // 이제부터 온 요청은 값이 같아도 새 요청
                        want = pending[key];
                        // 이미 그 밝기면 DDC 명령을 아낀다. 음량은 같은 값이어도 쓴다: 음소거를 푸는 일이 함께 있다
                        same = key != 4 && !failed.Contains(key) && want == written[key];
                    }
                }
                if (key < 0) break;
                if (same) continue;

                if (!WriteLevel(key, want))
                {
                    // 이 '값'만 포기한다. 다른 대상은 계속 쓴다 (교차검증 7 · 9번: 예전에는 하나가 실패하면 남은 대상을 모두 버렸다)
                    // 쓰는 도중이나 실패한 뒤에 새 요청이 오면 (같은 값이어도) 남겨 다시 쓴다. levelsQueued 가 켜져 있어
                    // SetLevel 이 줄을 새로 세우지 않으므로, 여기서 버리면 화면 숫자만 바뀌고 장치는 그대로였다 (CodeRabbit #24)
                    failed.Add(key);
                    lock (gate) { if (!asked.Contains(key)) pending[key] = written[key]; }
                    last.Remove(key);
                    Say(LevelTitle(key) + " — 응답이 없어요. 다시 시도해 주세요.", Tone.Warn);
                    continue;
                }
                lock (gate) written[key] = want;
                last[key] = want;
                // DDC/CI 는 명령 사이에 50ms 이상 쉬어야 한다. 바로 다음 명령을 보내면 모니터가 성공이라 답하고도 무시할 수 있다.
                dev.Pause(120);
            }

            // 다 쓴 대상은 다시 읽어 확인한다. 다르면(명령이 묻힌 경우) 한 번 더 쓴다
            foreach (var kv in last)
            {
                int key = kv.Key, value = kv.Value;
                int read = ReadLevel(key);
                if (read >= 0 && read != value)
                {
                    dev.Pause(150);
                    WriteLevel(key, value);
                    dev.Pause(150);
                    read = ReadLevel(key);
                }
                int final = read >= 0 ? read : value;
                bool more;
                // '그 사이 새 값이 왔나' 확인과 덮어쓰기를 한 잠금 안에서: 따로 잡으면 그 틈에 들어온 SetLevel 값을 final 로 덮어 잃는다
                lock (gate)
                {
                    more = asked.Contains(key);
                    if (!more)
                    {
                        pending[key] = written[key] = final;
                        var n = snap.Copy(); StoreLevel(n, key, final); Publish(n);
                    }
                }
                if (more) continue;   // 그 사이 새 값이 왔으면 그 값을 쓸 다음 차례가 알린다
                Notify();
                Say("✓  " + LevelTitle(key) + " " + final, key == 4 ? Tone.Sound : Tone.Light);
            }
            if (failed.Count > 0) ReadAll();
        }

        // ---------------- 전원 ----------------

        // 켤지 끌지는 화면에 남은 값이 아니라 지금 읽은 전원으로 정한다 (V_2.19). 받아들였으면 true.
        public bool TogglePower(int side)
        {
            if (!TryLock(side)) return false;
            Enqueue(delegate
            {
                // 화면 구성이 바뀌면 모니터 핸들도 바뀌므로 실행할 때마다 다시 찾는다.
                SideMonitor target;
                bool found = dev.SidesFrom(dev.EnumMonitors()).TryGetValue(side, out target);
                // 켜짐을 확인했을 때만 끈다(대기 04). 대기 중이거나 응답이 없으면 켜기(01)를 보낸다 — 켜진 모니터에 켜기는 해가 없다.
                int current = found ? dev.ReadPower(target) : -1;
                bool on = current != 1;
                bool ok = found && dev.SetPower(target, on);
                // 켜고 끈 직후에는 몇 초간 DDC 응답이 없으므로, 새 상태가 읽힐 때까지 기다린다 (V_1.4)
                int settled = ok ? dev.SettlePower(target, on) : current;
                dev.Pause(300);

                Update(delegate (DeviceSnapshot s) { s.Busy = false; s.BusyKey = 0; if (found) s.Powers[side] = settled; });
                string name = Names.Monitor(side);
                // 상태를 못 읽어 켜기를 시도한 경우: 끄려고 누른 사람이 '켰어요' 만 보면 헷갈린다
                string guess = current < 0 ? "  (전원 상태를 읽지 못해 켜기를 시도했어요)" : "";
                if (!found) Say(name + "를 찾지 못했어요.", Tone.Warn);
                // 성공은 명령을 보낸 것이 아니라, 다시 읽은 상태가 원하는 상태일 때만 (V_1.5, Codex 검토 6번)
                else if (ok && MonitorControl.AlreadyInState(settled, on)) Say("✓  " + name + "를 " + (on ? "켰어요." : "껐어요.") + guess, on ? Tone.Ok : Tone.Text);
                else if (ok && settled < 0) Say(name + "에 " + (on ? "켜기" : "끄기") + " 명령은 보냈지만 상태를 확인하지 못했어요." + guess, Tone.Warn);
                else if (ok) Say(name + "에 명령을 보냈지만 아직 " + (on ? "켜지지" : "꺼지지") + " 않았어요. 다시 시도해 주세요.", Tone.Warn);
                else Say(name + "가 응답하지 않았어요. 다시 시도해 주세요.", Tone.Warn);
                ReadAll();
                // 막 켜진 모니터는 몇 초간 밝기를 읽지 못할 수 있다 → 5초 뒤 한 번 더 읽는다
                if (on && ok) RefreshLater(AgainMs);
            });
            return true;
        }

        // ---------------- 소리 ----------------

        // 화면에 남은 값이 아니라 지금 읽은 음소거를 뒤집는다 (V_2.19). 차례로 실행되므로 빠르게 두 번 누르면 두 번 뒤집힌다.
        // 음량을 쓰면 음소거가 풀리므로 음량과 누른 순서를 지킨다 (CodeRabbit #24): 앞서 온 음량은 여기로 가져와 먼저 쓰고,
        // 나중에 온 음량은 WriteLevels 가 건너뛰었다가 뒤집은 다음에 쓴다.
        public bool ToggleMute()
        {
            int before = -1;   // 이 음소거보다 먼저 온, 아직 쓰지 않은 음량
            lock (gate)
            {
                if (snap.Busy || snap.Scene || snap.Volume < 0) return false;
                if (asked.Remove(4)) { before = pending[4]; volumesTaken++; }
                mutesQueued++;
            }
            Enqueue(delegate
            {
                lock (gate) mutesQueued--;
                bool volumeOk;
                try { volumeOk = before < 0 || WriteLevel(4, before); }
                finally { if (before >= 0) lock (gate) volumesTaken--; }   // 예외가 나도 내린다: 남으면 음량 표시가 영영 멈춘다
                lock (gate)
                {
                    if (before >= 0 && volumeOk) written[4] = before;
                    if (before >= 0 && !asked.Contains(4)) pending[4] = written[4];
                }
                if (!volumeOk) Say(LevelTitle(4) + " — 응답이 없어요. 다시 시도해 주세요.", Tone.Warn);

                bool cached;
                lock (gate) cached = snap.Muted;
                // 읽기와 쓰기를 같은 장치 하나에서 (그 사이 기본 출력이 바뀌어도 다른 장치에 쓰지 않게)
                bool read, now, ok;
                if (!volumeOk)
                {
                    // 앞선 음량이 실패하면 음소거가 풀리지 않은 채다 → 뒤집으면 거꾸로 풀린다. 누른 뜻(음량을 바꾸고 음소거)대로 음소거로 (V_3.4)
                    read = false; now = true;
                    ok = dev.SetMute(true);
                }
                else
                {
                    ok = dev.ToggleMute(out read, out now);
                    if (!read) { now = !cached; ok = dev.SetMute(now); }   // 못 읽었을 때만 화면 값을 믿는다
                }
                if (ok || read) Update(delegate (DeviceSnapshot s)   // 바꾸지 못했어도 방금 읽은 상태는 맞다
                {
                    if (asked.Contains(4)) return;                   // 뒤에 온 음량이 곧 음소거를 푼다 → 화면은 그 값 그대로
                    s.Muted = now;
                    if (before >= 0 && volumeOk) s.Volume = before;
                });
                if (ok) Say(now ? "음소거했어요" : "✓  음소거를 풀었어요", Tone.Sound);
                else Say("음소거를 바꾸지 못했어요", Tone.Warn);

                if (!volumeOk) ReadAll();
                // 기다리던 음량은 줄 끝에 다시 세우지 않고 여기서 쓴다: 그 사이 퇴근이 줄을 섰다면 퇴근 뒤에 음소거를 풀게 된다
                bool waiting;
                lock (gate) waiting = mutesQueued == 0 && asked.Contains(4);
                if (waiting) WriteLevels();
            });
            return true;
        }

        // name = 화면에 보이는 장치 이름 (알림 글에 씀)
        public bool SetOutput(string id, string name)
        {
            if (!TryLock(4)) return false;
            Enqueue(delegate
            {
                bool ok = dev.SetDefaultOutput(id);
                ReadAll();
                Update(delegate (DeviceSnapshot s) { s.Busy = false; s.BusyKey = 0; });
                if (ok) Say("✓  소리를 " + name + Names.Ro(name) + " 바꿨어요", Tone.Ok);
                else Say("출력 장치를 바꾸지 못했어요", Tone.Warn);
            });
            return true;
        }

        // ---------------- 최대 절전 · 장면 ----------------

        public bool Hibernate()
        {
            if (!TryLock(0)) return false;
            Enqueue(delegate
            {
                dev.Pause(300);   // 안내 글자가 그려질 시간
                bool ok = dev.Hibernate();
                // 깨어나면 여기로 돌아온다
                Update(delegate (DeviceSnapshot s) { s.Busy = false; s.BusyKey = 0; });
                if (ok) Say("✓  최대 절전 모드에서 돌아왔어요", Tone.Ok);
                else Say("최대 절전 모드로 들어가지 못했어요. Windows 전원 설정을 확인해 주세요.", Tone.Warn);
                ReadAll();
            });
            return true;
        }

        // 퇴근 · 작업 시작: 작업 스레드에서 work 를 돌리고, 끝나면 done 을 화면 스레드에서 부른다. 받아들였으면 true.
        // refreshAgain = 대기에서 깬 모니터는 몇 초 동안 '응답 없음'일 수 있어 5초 뒤 한 번 더 읽는다
        public bool RunScene(Func<IDevices, SceneResult> work, Action<SceneResult> done, bool refreshAgain)
        {
            lock (gate)
            {
                if (snap.Busy || snap.Scene) return false;
                var n = snap.Copy(); n.Scene = true; Publish(n);
            }
            Notify();
            Enqueue(delegate
            {
                SceneResult r;
                try { r = work(dev); }
                catch (Exception ex) { r = new SceneResult(); r.Problems.Add(ex.Message); }
                Update(delegate (DeviceSnapshot s) { s.Scene = false; });
                post(delegate { done(r); });
                ReadAll();
                if (refreshAgain) RefreshLater(AgainMs);
            });
            return true;
        }
    }
}
