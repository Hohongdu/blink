// 깜빡이 장치 경계 (V_3.0)
//   장치 서비스(DeviceService) · 장면(SceneControl)은 모니터 · 소리를 이 인터페이스로만 만진다.
//   실제 프로그램은 RealDevices(지금의 MonitorControl · AudioControl 을 그대로 부름), 시험 프로그램은 가짜 장치를 넣는다.
//   전원은 켜기(01) · 대기(04) 두 가지뿐이다 — 05(완전히 끔)를 보낼 길은 인터페이스에 없다.
using System;
using System.Collections.Generic;
using System.Threading;
using System.Windows.Forms;

namespace SideMonitorSwitch
{
    interface IDevices
    {
        // 모니터
        List<SideMonitor> EnumMonitors();
        Dictionary<int, SideMonitor> SidesFrom(List<SideMonitor> all);   // 1 왼쪽, 2 오른쪽 (처음 설정에서 고른 모니터)
        int ReadPower(SideMonitor m);                 // 1 켜짐, 2~5 대기 · 꺼짐, -1 응답 없음
        bool SetPower(SideMonitor m, bool on);        // 켜기 01 / 대기 04
        int SettlePower(SideMonitor m, bool on);      // 켜고 끈 뒤 새 상태가 읽힐 때까지 기다린 상태
        int ReadBrightness(SideMonitor m);            // 0~100, -1 = 읽지 못함
        bool SetBrightness(SideMonitor m, int value);
        int ReadLaptopBrightness();
        bool SetLaptopBrightness(int value);

        // 소리 (기본 출력 장치)
        int GetVolume();
        bool SetVolume(int percent);
        bool TryGetMute(out bool mute);
        bool SetMute(bool mute);
        bool ToggleMute(out bool read, out bool muted);   // 같은 장치에서 읽고 반대로 쓰기
        List<AudioDevice> ListOutputs();
        bool SetDefaultOutput(string id);

        // 바깥에서 소리가 바뀌면 알림 (V_3.1). 알림은 아무 스레드에서나 올 수 있다. 다시 부르면 처음부터 새로 듣는다.
        // 듣기 시작한 뒤와 기본 출력이 바뀐 뒤에는 FollowDefaultOutput 을 불러야 그 출력의 음량 알림이 온다.
        void WatchSound(Action volumeChanged, Action outputsChanged);
        bool FollowDefaultOutput();   // false = 기본 출력은 있는데 아직 듣지 못함 (막 바뀐 순간) → 조금 뒤 다시
        void StopWatching();

        bool Hibernate();          // 최대 절전 (깨어나면 돌아온다)
        void Pause(int ms);        // DDC 명령 사이 쉬기 · 기다리기 (가짜 장치는 바로 돌아온다)
    }

    sealed class RealDevices : IDevices
    {
        public static readonly RealDevices Instance = new RealDevices();

        public List<SideMonitor> EnumMonitors() { return MonitorControl.EnumMonitors(); }
        public Dictionary<int, SideMonitor> SidesFrom(List<SideMonitor> all) { return MonitorControl.SidesFrom(all); }
        public int ReadPower(SideMonitor m) { return MonitorControl.ReadPower(m); }
        public bool SetPower(SideMonitor m, bool on) { return MonitorControl.SetPower(m, on); }
        public int SettlePower(SideMonitor m, bool on) { return MonitorControl.SettlePower(m, on); }
        public int ReadBrightness(SideMonitor m) { int max; return MonitorControl.ReadBrightness(m, out max); }
        public bool SetBrightness(SideMonitor m, int value) { return MonitorControl.SetBrightness(m, value); }
        public int ReadLaptopBrightness() { return MonitorControl.ReadLaptopBrightness(); }
        public bool SetLaptopBrightness(int value) { return MonitorControl.SetLaptopBrightness(value); }

        public int GetVolume() { return AudioControl.GetVolume(); }
        public bool SetVolume(int percent) { return AudioControl.SetVolume(percent); }
        public bool TryGetMute(out bool mute) { return AudioControl.TryGetMute(out mute); }
        public bool SetMute(bool mute) { return AudioControl.SetMute(mute); }
        public bool ToggleMute(out bool read, out bool muted) { return AudioControl.ToggleMute(out read, out muted); }
        public List<AudioDevice> ListOutputs() { return AudioControl.ListOutputs(); }
        public bool SetDefaultOutput(string id) { return AudioControl.SetDefaultOutput(id); }

        AudioControl.Watcher watcher;   // 장치 서비스의 작업 스레드에서만 만진다

        public void WatchSound(Action volumeChanged, Action outputsChanged)
        {
            StopWatching();
            watcher = new AudioControl.Watcher(volumeChanged, outputsChanged);
        }

        public bool FollowDefaultOutput() { return watcher != null && watcher.Follow(); }

        public void StopWatching()
        {
            var w = watcher;
            watcher = null;
            if (w != null) w.Dispose();
        }

        // 세 번째 인자 true = 이 절전 동안 깨우기 타이머(Windows 업데이트 등)로 켜지지 않게 (V_1.8)
        public bool Hibernate()
        {
            try { return Application.SetSuspendState(PowerState.Hibernate, false, true); }
            catch { return false; }
        }

        public void Pause(int ms) { Thread.Sleep(ms); }
    }
}
