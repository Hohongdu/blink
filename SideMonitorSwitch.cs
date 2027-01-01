// 깜빡이 - 사이드 모니터 전원·밝기, 노트북 화면 밝기, 소리(음량·출력 장치)를 다루는 작은 프로그램
//
//   1단계: 1 = 전원, 2 = 밝기, 3 = 소리   (첫 화면 오른쪽 아래 '최대 절전 모드' 버튼: 누르면 바로 최대 절전)
//   전원: 1 켜기 / 2 끄기 → 1 왼쪽 / 2 오른쪽
//   밝기: 1 왼쪽 모니터 / 2 노트북 / 3 오른쪽 모니터 → 1 낮게 / 2 보통 / 3 밝게 (0 = 고급 설정: 드래그·숫자 입력·단위 버튼)
//   소리: 1 음량 (1 작게 / 2 보통 / 3 크게, 0 = 고급) / 2 출력 장치 (왼쪽 모니터 · 노트북 · 오른쪽 모니터 순)
//
// 명령줄로도 쓸 수 있습니다 (자세한 사용법은 인자 없이 잘못 넣으면 출력).
// 명령줄의 bright 번호는 화면 순서와 달리 예전 그대로 1 왼쪽 / 2 오른쪽 / 3 노트북 입니다 (스크립트 호환):
//   깜빡이.exe 2 1              → 왼쪽 끄기
//   깜빡이.exe bright 3 60      → 노트북 화면 밝기 60
//   깜빡이.exe vol 30 / mvol 1 50 / out 2 / status
//
// 화면(UI)은 SideMonitorSwitch.Ui.cs, 소리 제어는 SideMonitorSwitch.Audio.cs 에 있습니다.
// 빌드: build.ps1 (Windows 기본 .NET Framework 4 컴파일러 csc.exe 사용, C# 5 문법)

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Management;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Forms;

[assembly: System.Reflection.AssemblyTitle("깜빡이")]
[assembly: System.Reflection.AssemblyProduct("깜빡이")]
// 버전은 여기 두 줄만 바꾼다 (창 제목 'V_1.3' 도 여기서 만들어진다). 실행 파일 이름은 늘 깜빡이.exe
[assembly: System.Reflection.AssemblyFileVersion("3.4.0.0")]
[assembly: System.Reflection.AssemblyVersion("3.4.0.0")]

namespace SideMonitorSwitch
{
    static class Native
    {
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        public struct PHYSICAL_MONITOR
        {
            public IntPtr Handle;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string Description;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct RECT { public int Left, Top, Right, Bottom; }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        public struct MONITORINFOEX
        {
            public int cbSize;
            public RECT Monitor;
            public RECT Work;
            public uint Flags;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string DeviceName;
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        public struct DISPLAY_DEVICE
        {
            public int cb;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string DeviceName;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string DeviceString;
            public int StateFlags;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string DeviceID;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string DeviceKey;
        }

        public delegate bool MonitorEnumProc(IntPtr hMonitor, IntPtr hdc, ref RECT rect, IntPtr data);

        public const uint MONITORINFOF_PRIMARY = 1;
        public const uint EDD_GET_DEVICE_INTERFACE_NAME = 1;

        [DllImport("user32.dll")] public static extern bool SetProcessDPIAware();
        [DllImport("user32.dll")] public static extern bool EnumDisplayMonitors(IntPtr hdc, IntPtr clip, MonitorEnumProc proc, IntPtr data);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern bool GetMonitorInfo(IntPtr hMonitor, ref MONITORINFOEX info);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern bool EnumDisplayDevices(string device, uint index, ref DISPLAY_DEVICE dd, uint flags);
        [DllImport("kernel32.dll")] public static extern bool AttachConsole(int processId);
        [DllImport("dwmapi.dll")] public static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);
        public const int DWMWA_USE_IMMERSIVE_DARK_MODE = 20;

        [DllImport("dxva2.dll")] public static extern bool GetNumberOfPhysicalMonitorsFromHMONITOR(IntPtr hMonitor, out uint count);
        [DllImport("dxva2.dll")] public static extern bool GetPhysicalMonitorsFromHMONITOR(IntPtr hMonitor, uint count, [Out] PHYSICAL_MONITOR[] monitors);
        [DllImport("dxva2.dll")] public static extern bool DestroyPhysicalMonitors(uint count, PHYSICAL_MONITOR[] monitors);
        [DllImport("dxva2.dll")] public static extern bool GetVCPFeatureAndVCPFeatureReply(IntPtr hMonitor, byte code, IntPtr type, out uint current, out uint maximum);
        [DllImport("dxva2.dll")] public static extern bool SetVCPFeature(IntPtr hMonitor, byte code, uint value);
    }

    class SideMonitor
    {
        public int Side;            // 1 = 왼쪽, 2 = 오른쪽
        public IntPtr HMonitor;
        public string Device;       // 예: \\.\DISPLAY5
        public string Model;        // 예: ZEUSLAP-HDMI
        public Rectangle Bounds;
        public string Id;           // EDID 장치 ID, 예: APT1600\5&23CD59&0&UID4352 (처음 설정에서 고른 모니터를 알아보는 데 씀, V_2.12)
        public bool Primary;        // 주 화면 (노트북)

        public int CenterX { get { return Bounds.Left + Bounds.Width / 2; } }
        public string SideName { get { return MonitorControl.SideName(Side); } }
    }

    static class MonitorControl
    {
        const byte VcpPowerMode = 0xD6;
        const uint PowerOn = 1;
        // 04 = 대기(DPM off). 05(완전 끄기)는 DDC 응답까지 꺼져 전원 버튼을 눌러야 할 수 있어 쓰지 않는다.
        const uint PowerStandby = 4;

        public static string SideName(int side) { return side == 1 ? "왼쪽" : "오른쪽"; }

        // 이미 원하는 전원 상태인가: 켜기 → 켜짐(1), 끄기 → 대기·꺼짐(2~5). 상태를 못 읽었으면(-1) false (그대로 실행)
        public static bool AlreadyInState(int power, bool on) { return on ? power == 1 : power > 1; }

        public static string PowerText(int value)
        {
            if (value == 1) return "켜짐";
            if (value >= 2 && value <= 5) return "꺼짐(대기)";
            return "응답 없음";
        }

        // 왼쪽 · 오른쪽 모니터. 처음 설정을 마쳤으면 저장한 장치 ID 로, 아니면 위치로 고른다 (V_2.12)
        public static Dictionary<int, SideMonitor> FindSideMonitors()
        {
            return SidesFrom(EnumMonitors());
        }

        public static Dictionary<int, SideMonitor> SidesFrom(List<SideMonitor> all)
        {
            if (!MonitorSetup.Done) return GuessSides(all);
            var result = new Dictionary<int, SideMonitor>();
            string l = MonitorSetup.LeftId, r = MonitorSetup.RightId;
            foreach (var m in all)
            {
                if (m.Primary) continue;
                if (l.Length > 0 && m.Id == l && !result.ContainsKey(1)) { m.Side = 1; result[1] = m; }
                else if (r.Length > 0 && m.Id == r && !result.ContainsKey(2)) { m.Side = 2; result[2] = m; }
            }
            return result;
        }

        // 위치로 고르기 (설정 전 · 처음 설정의 기본값):
        // 주 모니터를 기준으로, 가운데 x좌표가 더 왼쪽이면 왼쪽 모니터, 오른쪽이면 오른쪽 모니터.
        // 한쪽에 여러 대가 있으면 주 모니터에 가장 가까운 것을 고른다.
        public static Dictionary<int, SideMonitor> GuessSides(List<SideMonitor> all)
        {
            var result = new Dictionary<int, SideMonitor>();
            SideMonitor primary = null;
            foreach (var m in all) if (m.Primary) primary = m;
            if (primary == null) return result;
            int primaryCenter = primary.CenterX;

            SideMonitor left = null, right = null;
            foreach (var m in all)
            {
                if (m.Primary) continue;
                if (m.CenterX < primaryCenter) { if (left == null || m.CenterX > left.CenterX) left = m; }
                else { if (right == null || m.CenterX < right.CenterX) right = m; }
            }
            if (left != null) { left.Side = 1; result[1] = left; }
            if (right != null) { right.Side = 2; result[2] = right; }
            return result;
        }

        // 연결된 화면 모두 (주 화면 포함). 주 화면이 아닌 것은 모델명까지 찾는다.
        public static List<SideMonitor> EnumMonitors()
        {
            var list = new List<SideMonitor>();
            Native.MonitorEnumProc proc = delegate (IntPtr hMonitor, IntPtr hdc, ref Native.RECT rect, IntPtr data)
            {
                var info = new Native.MONITORINFOEX();
                info.cbSize = Marshal.SizeOf(info);
                if (!Native.GetMonitorInfo(hMonitor, ref info)) return true;
                var bounds = Rectangle.FromLTRB(info.Monitor.Left, info.Monitor.Top, info.Monitor.Right, info.Monitor.Bottom);
                list.Add(new SideMonitor { HMonitor = hMonitor, Device = info.DeviceName, Bounds = bounds, Primary = (info.Flags & Native.MONITORINFOF_PRIMARY) != 0 });
                return true;
            };
            Native.EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, proc, IntPtr.Zero);
            GC.KeepAlive(proc);

            foreach (var m in list)
            {
                m.Id = InterfaceId(m.Device) ?? m.Device.ToUpperInvariant();
                m.Model = m.Primary ? "주 화면" : (LookupModel(m.Device) ?? m.Device.Replace("\\\\.\\", ""));
            }
            return list;
        }

        // \\.\DISPLAYn → EDID 장치 ID "APT1600\5&23CD59&0&UID4352" (모델 + 연결 위치). 화면 번호(DISPLAYn)와 달리 배치를 바꿔도 그대로다.
        public static string InterfaceId(string device)
        {
            try
            {
                var dd = new Native.DISPLAY_DEVICE();
                dd.cb = Marshal.SizeOf(dd);
                if (!Native.EnumDisplayDevices(device, 0, ref dd, Native.EDD_GET_DEVICE_INTERFACE_NAME)) return null;
                // 예: \\?\DISPLAY#APT1600#5&23cd59&0&UID4352#{guid}
                string[] parts = dd.DeviceID.Split('#');
                if (parts.Length < 3) return null;
                return (parts[1] + "\\" + parts[2]).ToUpperInvariant();
            }
            catch { return null; }
        }

        // \\.\DISPLAYn → EDID 모델명(WmiMonitorID.UserFriendlyName)
        static string LookupModel(string device)
        {
            try
            {
                string id = InterfaceId(device);
                if (id == null) return null;
                string prefix = "DISPLAY\\" + id;

                using (var searcher = new ManagementObjectSearcher("root\\wmi", "SELECT InstanceName, UserFriendlyName FROM WmiMonitorID"))
                {
                    foreach (ManagementObject mo in searcher.Get())
                    {
                        string instance = ((mo["InstanceName"] as string) ?? "").ToUpperInvariant();
                        if (!instance.StartsWith(prefix)) continue;
                        var raw = mo["UserFriendlyName"] as ushort[];
                        if (raw == null) return null;
                        var sb = new StringBuilder();
                        foreach (ushort c in raw) if (c != 0) sb.Append((char)c);
                        return sb.Length > 0 ? sb.ToString().Trim() : null;
                    }
                }
            }
            catch { }
            return null;
        }

        static bool WithPhysicalHandle(SideMonitor m, Func<IntPtr, bool> action)
        {
            uint count;
            if (!Native.GetNumberOfPhysicalMonitorsFromHMONITOR(m.HMonitor, out count) || count == 0) return false;
            var monitors = new Native.PHYSICAL_MONITOR[count];
            if (!Native.GetPhysicalMonitorsFromHMONITOR(m.HMonitor, count, monitors)) return false;
            try { return action(monitors[0].Handle); }
            finally { Native.DestroyPhysicalMonitors(count, monitors); }
        }

        // 1 = 켜짐, 2~5 = 대기/꺼짐, -1 = 응답 없음
        // 상태가 바뀌는 중인 모니터는 잠깐 DDC 에 답하지 않으므로, 못 읽으면 0.2초 뒤 두 번 더 읽는다 (V_1.4)
        public static int ReadPower(SideMonitor m)
        {
            for (int i = 0; i < 3; i++)
            {
                int p = ReadPowerOnce(m);
                if (p >= 0) return p;
                Thread.Sleep(200);
            }
            return -1;
        }

        // 전원 명령 뒤: 모니터가 새 상태를 알려 줄 때까지 0.5초마다 읽는다 (켜기 최대 8초, 끄기 최대 4초).
        // V_1.3 까지는 정해진 시간 뒤 한 번만 읽어 '응답 없음'이 남고, 꺼진 모니터에 끄기를 막지 못했다.
        public static int SettlePower(SideMonitor m, bool on)
        {
            DateTime end = DateTime.Now.AddMilliseconds(on ? 8000 : 4000);
            int p = -1;
            while (DateTime.Now < end)
            {
                Thread.Sleep(500);
                p = ReadPowerOnce(m);
                if (AlreadyInState(p, on)) break;
            }
            return p;
        }

        static int ReadPowerOnce(SideMonitor m)
        {
            int value = -1;
            WithPhysicalHandle(m, delegate (IntPtr h)
            {
                uint current, maximum;
                if (!Native.GetVCPFeatureAndVCPFeatureReply(h, VcpPowerMode, IntPtr.Zero, out current, out maximum)) return false;
                value = (int)current;
                return true;
            });
            return value;
        }

        // 막 깨어난 모니터는 신호를 다시 잡는 동안 DDC에 답하지 않으므로 몇 번 다시 시도한다.
        public static bool SetPower(SideMonitor m, bool on)
        {
            uint value = on ? PowerOn : PowerStandby;
            int tries = on ? 3 : 2;
            for (int i = 0; i < tries; i++)
            {
                if (WithPhysicalHandle(m, delegate (IntPtr h) { return Native.SetVCPFeature(h, VcpPowerMode, value); }))
                    return true;
                Thread.Sleep(1000);
            }
            return false;
        }

        // ---- 밝기 (VCP 0x10) ----
        const byte VcpBrightness = 0x10;

        // 현재 밝기, 읽지 못하면 -1. max 는 모니터가 알려준 최댓값(보통 100).
        public static int ReadBrightness(SideMonitor m, out int max)
        {
            int value = -1, top = 100;
            for (int i = 0; i < 3 && value < 0; i++)
            {
                WithPhysicalHandle(m, delegate (IntPtr h)
                {
                    uint current, maximum;
                    if (!Native.GetVCPFeatureAndVCPFeatureReply(h, VcpBrightness, IntPtr.Zero, out current, out maximum)) return false;
                    value = (int)current;
                    if (maximum > 0) top = (int)maximum;
                    return true;
                });
                if (value < 0) Thread.Sleep(200);
            }
            max = top;
            return value;
        }

        public static bool SetBrightness(SideMonitor m, int value)
        {
            return SetVcp(m, VcpBrightness, value);
        }

        // ---- 모니터 자체 스피커 음량 (VCP 0x62) ----
        const byte VcpVolume = 0x62;

        public static int ReadMonitorVolume(SideMonitor m)
        {
            int value = -1;
            WithPhysicalHandle(m, delegate (IntPtr h)
            {
                uint current, maximum;
                if (!Native.GetVCPFeatureAndVCPFeatureReply(h, VcpVolume, IntPtr.Zero, out current, out maximum)) return false;
                value = (int)current;
                return true;
            });
            return value;
        }

        public static bool SetMonitorVolume(SideMonitor m, int value) { return SetVcp(m, VcpVolume, value); }

        static bool SetVcp(SideMonitor m, byte code, int value)
        {
            uint v = (uint)Math.Max(0, Math.Min(100, value));
            for (int i = 0; i < 3; i++)
            {
                if (WithPhysicalHandle(m, delegate (IntPtr h) { return Native.SetVCPFeature(h, code, v); }))
                    return true;
                Thread.Sleep(300);
            }
            return false;
        }

        // ---- 노트북 내장 화면 밝기 (WMI) ----
        public static int ReadLaptopBrightness()
        {
            try
            {
                using (var s = new ManagementObjectSearcher("root\\wmi", "SELECT CurrentBrightness FROM WmiMonitorBrightness"))
                    foreach (ManagementObject mo in s.Get())
                        return Convert.ToInt32(mo["CurrentBrightness"]);
            }
            catch { }
            return -1;
        }

        public static bool SetLaptopBrightness(int value)
        {
            try
            {
                using (var mc = new ManagementClass("root\\wmi", "WmiMonitorBrightnessMethods", null))
                    foreach (ManagementObject mo in mc.GetInstances())
                    {
                        // 메서드가 돌려준 값이 있으면 0(성공)인지 본다. 호출 자체가 실패하면 예외 → false (V_1.5, Codex 검토 5번)
                        object r = mo.InvokeMethod("WmiSetBrightness", new object[] { (uint)1, (byte)Math.Max(0, Math.Min(100, value)) });
                        return r == null || Convert.ToInt64(r) == 0;
                    }
            }
            catch { }
            return false;
        }
    }

    // 처음 설정에서 고른 모니터 (HKCU\Software\Kkambbagi) (V_2.12)
    static class MonitorSetup
    {
        const string KeyPath = @"Software\Kkambbagi";

        // 처음 설정을 마쳤는지 (마치면 왼쪽/오른쪽을 위치가 아니라 저장한 장치 ID 로 찾는다)
        public static bool Done
        {
            get { return MiniSettings.Get("SetupDone", 0) == 1; }
            set { MiniSettings.Set("SetupDone", value ? 1 : 0); }
        }

        // 처음 설정을 한 번 띄웠는지 (나중에 · 닫기를 골라도 다시 자동으로 띄우지 않는다)
        public static bool Asked
        {
            get { return MiniSettings.Get("SetupAsked", 0) == 1; }
            set { MiniSettings.Set("SetupAsked", value ? 1 : 0); }
        }

        public static string LeftId { get { return GetStr("MonLeft"); } set { SetStr("MonLeft", value); } }
        public static string RightId { get { return GetStr("MonRight"); } set { SetStr("MonRight", value); } }
        // 설정할 때 연결돼 있던 모니터 ID 들 (; 로 구분). 여기 없는 모니터가 나타나면 '새 모니터' 로 알린다
        public static string Known { get { return GetStr("MonKnown"); } set { SetStr("MonKnown", value); } }

        static string GetStr(string name)
        {
            try
            {
                using (var k = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(KeyPath))
                {
                    string s = k == null ? null : k.GetValue(name) as string;
                    return s ?? "";
                }
            }
            catch { return ""; }
        }

        static void SetStr(string name, string value)
        {
            try { using (var k = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(KeyPath)) k.SetValue(name, value ?? "", Microsoft.Win32.RegistryValueKind.String); }
            catch { }
        }
    }

    static class Cli
    {
        public static int Run(string[] args)
        {
            Native.AttachConsole(-1);   // 명령 프롬프트/PowerShell에서 실행했을 때 그 창에 출력
            Console.WriteLine();
            string cmd = args.Length > 0 ? args[0].ToLowerInvariant() : "";
            int level = 0;

            // quit : 트레이에 떠 있는 깜빡이를 끈다 (빌드 스크립트가 패치 전에 씀, V_1.9)
            if (args.Length == 1 && cmd == "quit")
            {
                bool sent = SingleInstance.Signal(SingleInstance.QuitEventName);
                Console.WriteLine(sent ? "실행 중인 깜빡이에 종료를 알렸습니다" : "실행 중인 깜빡이가 없습니다");
                return sent ? 0 : 5;
            }

            // autostart on|off : Windows 시작 때 트레이로 실행
            if (args.Length == 2 && cmd == "autostart" && (args[1] == "on" || args[1] == "off"))
            {
                bool ok = AutoStart.Set(args[1] == "on");
                Console.WriteLine("Windows 시작 때 실행: " + (AutoStart.IsOn ? "켬" : "끔") + (ok ? "" : " (바꾸지 못함)"));
                return ok ? 0 : 1;
            }

            // battery : 마지막으로 바꾼 충전 한도,  battery 80|100 : 바꾸기 (관리자 승인 창이 뜸) (V_3.3)
            if (cmd == "battery" && (args.Length == 1 || (args.Length == 2 && IsCharge(args[1], out level))))
            {
                if (args.Length == 1) { Console.WriteLine("배터리 충전: " + ChargeLimit.Name(ChargeLimit.Remembered) + " (깜빡이에서 마지막으로 바꾼 값)"); return 0; }
                ChargeResult cr = ChargeLimit.Change(level, IntPtr.Zero, delegate { Console.WriteLine("BIOS 가 아직 답하지 않아 기다리는 중…"); });
                Console.WriteLine("배터리 충전 " + ChargeLimit.Name(level) + ": " + ChargeLimit.Explain(cr));
                return (int)cr;
            }
            // battery-apply 80|100 : 깜빡이가 자기 자신을 관리자로 실행할 때만 쓴다. 결과는 종료 코드
            if (args.Length == 2 && cmd == "battery-apply" && IsCharge(args[1], out level)) return (int)ChargeLimit.ApplyHere(level);

            var sides = MonitorControl.FindSideMonitors();

            if (args.Length == 1 && cmd == "status")
            {
                foreach (int side in new[] { 1, 2 })
                {
                    SideMonitor m;
                    if (!sides.TryGetValue(side, out m)) { Console.WriteLine(MonitorControl.SideName(side) + ": 연결 안 됨"); continue; }
                    int max, bright = MonitorControl.ReadBrightness(m, out max);
                    int mv = MonitorControl.ReadMonitorVolume(m);
                    Console.WriteLine(m.SideName + ": " + m.Model + " (" + m.Device + ") - " + MonitorControl.PowerText(MonitorControl.ReadPower(m))
                                      + ", 밝기 " + (bright < 0 ? "응답 없음" : bright.ToString())
                                      + ", 모니터 음량 " + (mv < 0 ? "응답 없음" : mv.ToString()));
                }
                int lb = MonitorControl.ReadLaptopBrightness();
                Console.WriteLine("노트북 화면: 밝기 " + (lb < 0 ? "응답 없음" : lb.ToString()));
                Console.WriteLine("Windows 음량: " + AudioControl.GetVolume() + (AudioControl.GetMute() ? " (음소거)" : ""));
                PrintOutputs();
                return 0;
            }

            // bright <1=왼쪽|2=오른쪽|3=노트북> <0~100>
            if (args.Length == 3 && cmd == "bright" && (IsChoice(args[1]) || args[1] == "3") && IsLevel(args[2], out level))
            {
                if (args[1] == "3")
                {
                    bool okL = MonitorControl.SetLaptopBrightness(level);
                    // 쓴 뒤 다시 읽어 실제 값을 함께 알려 준다 (노트북은 지원하는 단계로 맞춰질 수 있음)
                    int now = okL ? MonitorControl.ReadLaptopBrightness() : -1;
                    Console.WriteLine("노트북 화면: 밝기 " + level + (okL ? " 완료" + (now >= 0 ? " (지금 " + now + ")" : "") : " 실패"));
                    return okL ? 0 : 1;
                }
                SideMonitor m;
                if (!FindSide(sides, args[1], out m)) return 3;
                bool ok = MonitorControl.SetBrightness(m, level);
                Console.WriteLine(m.SideName + " " + m.Model + ": 밝기 " + level + (ok ? " 완료" : " 실패 (응답 없음)"));
                return ok ? 0 : 1;
            }

            // vol <0~100> : Windows 음량 (음소거도 풀림)
            if (args.Length == 2 && cmd == "vol" && IsLevel(args[1], out level))
            {
                bool ok = AudioControl.SetVolume(level) && AudioControl.SetMute(false);   // 음량을 못 바꿨으면 음소거를 풀지 않는다 (V_3.4)
                Console.WriteLine("Windows 음량 " + level + (ok ? " 완료" : " 실패"));
                return ok ? 0 : 1;
            }

            // mvol <1|2> <0~100> : 모니터 자체 스피커 음량
            if (args.Length == 3 && cmd == "mvol" && IsChoice(args[1]) && IsLevel(args[2], out level))
            {
                SideMonitor m;
                if (!FindSide(sides, args[1], out m)) return 3;
                bool ok = MonitorControl.SetMonitorVolume(m, level);
                Console.WriteLine(m.SideName + " " + m.Model + ": 모니터 음량 " + level + (ok ? " 완료" : " 실패 (응답 없음)"));
                return ok ? 0 : 1;
            }

            // out : 출력 장치 목록,  out <번호> : 기본 출력 바꾸기
            if (cmd == "out" && args.Length <= 2)
            {
                var outs = ListOutputs();
                int n;
                if (outs == null) { PrintOutputs(); return 1; }
                if (args.Length == 1) { PrintOutputs(); return 0; }
                if (int.TryParse(args[1], out n) && n >= 1 && n <= outs.Count)
                {
                    bool ok = AudioControl.SetDefaultOutput(outs[n - 1].Id);
                    Console.WriteLine("출력 장치 → " + outs[n - 1].Name + (ok ? " 완료" : " 실패"));
                    return ok ? 0 : 1;
                }
            }

            if (args.Length == 2 && IsChoice(args[0]) && IsChoice(args[1]))
            {
                bool on = args[0] == "1";
                SideMonitor m;
                if (!FindSide(sides, args[1], out m)) return 3;
                // 이미 켜져 있는데 켜기 / 이미 꺼져 있는데 끄기 → 아무것도 하지 않는다
                if (MonitorControl.AlreadyInState(MonitorControl.ReadPower(m), on))
                {
                    Console.WriteLine(m.SideName + " " + m.Model + ": 이미 " + (on ? "켜져" : "꺼져") + " 있어 " + (on ? "켜기" : "끄기") + "를 하지 않았습니다");
                    return 4;
                }
                bool ok = MonitorControl.SetPower(m, on);
                Console.WriteLine(m.SideName + " " + m.Model + ": " + (on ? "켜기" : "끄기") + (ok ? " 완료" : " 실패 (응답 없음)"));
                return ok ? 0 : 1;
            }

            // scene 1 : 작업 시작,  scene 2 : 퇴근 (+ 최대 절전),  scene 2 nosleep : 퇴근하되 절전은 하지 않음
            if (cmd == "scene" && (args.Length == 2 || (args.Length == 3 && args[2].ToLowerInvariant() == "nosleep")) && IsChoice(args[1]))
            {
                Action<string> say = delegate (string t) { Console.WriteLine("  … " + t); };
                SceneResult sr = args[1] == "1" ? SceneControl.Start(say) : SceneControl.Leave(args.Length == 2, say);
                Console.WriteLine(args[1] == "1" ? "작업 시작" + (sr.HadSave ? " (저장한 설정으로)" : " (저장한 설정 없음 · 모니터 켜기와 음소거 풀기만)") : "퇴근");
                foreach (string d in sr.Done) Console.WriteLine("  ✓ " + d);
                foreach (string p in sr.Problems) Console.WriteLine("  ✕ " + p);
                if (sr.HibernateFailed) Console.WriteLine("  ✕ 최대 절전 모드로 들어가지 못했어요");
                return sr.Problems.Count == 0 && !sr.HibernateFailed ? 0 : 1;
            }

            Console.WriteLine("사용법: 깜빡이.exe <1=켜기|2=끄기> <1=왼쪽|2=오른쪽>");
            Console.WriteLine("        깜빡이.exe bright <1=왼쪽|2=오른쪽|3=노트북> <0~100>");
            Console.WriteLine("        깜빡이.exe vol <0~100>            Windows 음량");
            Console.WriteLine("        깜빡이.exe mvol <1|2> <0~100>     모니터 자체 스피커 음량");
            Console.WriteLine("        깜빡이.exe out [번호]             출력 장치 목록 / 바꾸기");
            Console.WriteLine("        깜빡이.exe scene <1=작업 시작|2=퇴근> [nosleep]");
            Console.WriteLine("        깜빡이.exe battery [80|100]        배터리 충전 한도 보기 / 바꾸기 (관리자 승인)");
            Console.WriteLine("        깜빡이.exe autostart <on|off>      Windows 시작 때 트레이로 실행");
            Console.WriteLine("        깜빡이.exe quit                    트레이의 깜빡이 끄기");
            Console.WriteLine("        깜빡이.exe status");
            return 2;
        }

        // 읽지 못하면 null
        static List<AudioDevice> ListOutputs()
        {
            try { return AudioControl.ListOutputs(); }
            catch { return null; }
        }

        static void PrintOutputs()
        {
            var outs = ListOutputs();
            if (outs == null) { Console.WriteLine("출력 장치: 읽지 못했습니다"); return; }
            Console.WriteLine("출력 장치:");
            for (int i = 0; i < outs.Count; i++)
                Console.WriteLine("  " + (i + 1) + ". " + outs[i].Name + (outs[i].IsDefault ? "  ← 사용 중" : ""));
        }

        static bool FindSide(Dictionary<int, SideMonitor> sides, string arg, out SideMonitor m)
        {
            int sideNo = arg == "1" ? 1 : 2;
            if (sides.TryGetValue(sideNo, out m)) return true;
            Console.WriteLine(MonitorControl.SideName(sideNo) + " 모니터를 찾지 못했습니다.");
            return false;
        }

        static bool IsCharge(string s, out int v) { return int.TryParse(s, out v) && ChargeLimit.IsLimit(v); }

        static bool IsLevel(string s, out int v) { return int.TryParse(s, out v) && v >= 0 && v <= 100; }

        static bool IsChoice(string s) { return s == "1" || s == "2"; }
    }

    static class Program
    {
        [STAThread]
        static int Main(string[] args)
        {
            Native.SetProcessDPIAware();
            bool trayStart = args.Length == 1 && args[0] == "--tray";   // Windows 시작 때: 창 없이 트레이로 (V_1.9)
            if (args.Length > 0 && !trayStart) return Cli.Run(args);

            // 한 번만 실행: 이미 켜져 있으면 그 창을 보여 달라고 알리고 끝낸다 (자동 실행으로 켜진 경우는 조용히 끝냄)
            bool first;
            using (var mutex = new Mutex(true, SingleInstance.MutexName, out first))
            {
                if (!first)
                {
                    if (!trayStart) SingleInstance.Signal(SingleInstance.ShowEventName);
                    return 0;
                }
                using (var show = new EventWaitHandle(false, EventResetMode.AutoReset, SingleInstance.ShowEventName))
                using (var quit = new EventWaitHandle(false, EventResetMode.AutoReset, SingleInstance.QuitEventName))
                {
                    Application.EnableVisualStyles();
                    Application.SetCompatibleTextRenderingDefault(false);
                    Application.Run(new MainForm(trayStart, show, quit));
                }
                GC.KeepAlive(mutex);
            }
            return 0;
        }
    }
}
