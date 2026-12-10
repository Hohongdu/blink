// 가짜 장치: Mac 이 아닌 곳(또는 --demo)에서 화면 흐름만 미리 보기 위한 것. 실제 장치는 건드리지 않는다.
using Kkambbagi.Core;

namespace Kkambbagi.Platform;

public sealed class DemoBackend : IDeviceBackend
{
    readonly Dictionary<int, int> power = new() { [1] = 1, [2] = 4 };
    readonly Dictionary<int, int> bright = new() { [1] = 58, [2] = 30 };
    int laptop = 60, volume = 30;
    bool muted;
    string defaultOut = "left";

    public string PlatformLabel => "화면 미리보기 · 가짜 장치";
    public string SleepLabel => "잠자기";

    static void Wait() => Thread.Sleep(120);   // 실제 장치처럼 약간 늦게 답한다

    public Dictionary<int, SideMonitor> FindSideMonitors() => new()
    {
        [1] = new SideMonitor { Side = 1, Model = "ZEUSLAP-HDMI" },
        [2] = new SideMonitor { Side = 2, Model = "HG560T34" }
    };

    public int ReadPower(SideMonitor m) { Wait(); return power[m.Side]; }
    public bool SetPower(SideMonitor m, bool on) { Wait(); power[m.Side] = on ? 1 : 4; return true; }
    public int ReadBrightness(SideMonitor m) { Wait(); return bright[m.Side]; }
    public bool SetBrightness(SideMonitor m, int v) { Wait(); bright[m.Side] = v; return true; }
    public int ReadLaptopBrightness() => laptop;
    public bool SetLaptopBrightness(int v) { laptop = v; return true; }
    public int GetVolume() => volume;
    public bool SetVolume(int v) { volume = v; return true; }
    public bool GetMute() => muted;
    public bool SetMute(bool m) { muted = m; return true; }

    public List<OutputDevice> ListOutputs(Dictionary<int, SideMonitor> sides) => new()
    {
        new OutputDevice { Id = "left", Name = "ZEUSLAP-HDMI", Side = 1, IsDefault = defaultOut == "left" },
        new OutputDevice { Id = "mac", Name = "MacBook Pro 스피커", IsBuiltIn = true, IsDefault = defaultOut == "mac" },
        new OutputDevice { Id = "right", Name = "HG560T34", Side = 2, IsDefault = defaultOut == "right" }
    };

    public bool SetDefaultOutput(string id) { defaultOut = id; return true; }
    public bool Sleep() => false;   // 미리보기에서는 잠자기를 하지 않는다
}
