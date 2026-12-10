// 깜빡이 공통 부분: 운영체제와 상관없는 규칙·이름·장치 인터페이스
namespace Kkambbagi.Core;

// 사이드 모니터 하나 (Side: 1 왼쪽, 2 오른쪽)
public sealed class SideMonitor
{
    public int Side;
    public string Model = "";      // 예: ZEUSLAP-HDMI
    public object Handle;          // 운영체제별 제어 핸들
}

public sealed class OutputDevice
{
    public string Id = "";
    public string Name = "";       // 운영체제가 알려 주는 장치 이름
    public bool IsDefault;
    public bool IsBuiltIn;         // 노트북 내장 스피커
    public int Side;               // 모니터 스피커면 1/2, 아니면 0
}

// 운영체제별 장치 제어. Windows 판의 MonitorControl / AudioControl 과 같은 일을 한다.
// 값: 전원 1 = 켜짐, 2~5 = 대기·꺼짐, -1 = 못 읽음 / 밝기·음량 0~100, -1 = 못 읽음
public interface IDeviceBackend
{
    string PlatformLabel { get; }          // 창 제목 뒤에 붙는 설명
    string SleepLabel { get; }             // 첫 화면 버튼 글자 ("최대 절전 모드" / "잠자기")

    Dictionary<int, SideMonitor> FindSideMonitors();
    int ReadPower(SideMonitor m);
    bool SetPower(SideMonitor m, bool on);
    int ReadBrightness(SideMonitor m);
    bool SetBrightness(SideMonitor m, int value);

    int ReadLaptopBrightness();
    bool SetLaptopBrightness(int value);

    int GetVolume();
    bool SetVolume(int value);
    bool GetMute();
    bool SetMute(bool mute);
    List<OutputDevice> ListOutputs(Dictionary<int, SideMonitor> sides);
    bool SetDefaultOutput(string id);

    bool Sleep();
}

public static class PowerRule
{
    // 이미 원하는 전원 상태인가: 켜기 → 1, 끄기 → 2~5. 못 읽었으면(-1) false (막지 않음)
    public static bool AlreadyInState(int power, bool on) => on ? power == 1 : power > 1;

    public static string PowerText(int p) => p switch
    {
        1 => "켜짐",
        2 or 3 or 4 => "꺼짐(대기)",
        5 => "꺼짐",
        _ => "응답 없음"
    };
}

// 화면에 보이는 장치 이름은 모두 여기서 만든다 (Windows 판 V_1.1 이름 통일과 같은 규칙)
public static class Names
{
    public const string Laptop = "노트북";
    public static string SideName(int side) => side == 1 ? "왼쪽" : "오른쪽";
    public static string Monitor(int side) => SideName(side) + " 모니터";
    // 밝기 대상 번호: 1 왼쪽, 2 오른쪽, 3 노트북
    public static string Target(int key) => key == 3 ? Laptop : Monitor(key);

    public static string Output(OutputDevice d)
    {
        if (d.Side > 0) return Monitor(d.Side);
        if (d.IsBuiltIn) return Laptop;
        if (d.Name.Contains("Headphone", StringComparison.OrdinalIgnoreCase) || d.Name.Contains("헤드폰")) return "헤드폰";
        return d.Name;
    }

    // 받침에 맞춰 "로/으로": 노트북으로, 왼쪽 모니터로
    public static string Ro(string word)
    {
        if (string.IsNullOrEmpty(word)) return "(으)로";
        char c = word[^1];
        if (c < 0xAC00 || c > 0xD7A3) return "(으)로";
        int jong = (c - 0xAC00) % 28;
        return jong == 0 || jong == 8 ? "로" : "으로";
    }
}
