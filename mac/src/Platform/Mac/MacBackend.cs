// macOS (Apple Silicon) 장치 제어. Windows 판과 같은 값 규칙을 쓴다.
//   외부 모니터: IOAVService 로 DDC/CI (전원 D6 — 끄기는 대기 04 만, 밝기 10)
//   노트북 화면: DisplayServices
//   소리: CoreAudio
//   잠자기: pmset sleepnow (Mac 은 관리자 권한 없이 바로 최대 절전에 들어가는 방법이 없어 '잠자기'로 둔다)
using System.Diagnostics;
using System.Runtime.InteropServices;
using Kkambbagi.Core;

namespace Kkambbagi.Platform.Mac;

public sealed class MacBackend : IDeviceBackend
{
    public string PlatformLabel => "macOS 시험판";
    public string SleepLabel => "잠자기";

    // DDC/CI: 모니터 I2C 주소 0x37, 보내는 쪽 주소 0x51, 받는 쪽 0x6E
    const uint DdcChip = 0x37, DdcData = 0x51;
    const byte VcpPower = 0xD6, VcpBrightness = 0x10;
    static readonly object ddcLock = new();   // DDC 명령은 한 번에 하나씩

    // ================= 모니터 찾기 =================

    sealed class AvEntry
    {
        public string ProductName = "";
        public long ProductId = -1, VendorId = -1;
        public IntPtr Service;
    }

    // 레지스트리 항목 ID → IOAVService (다시 찾을 때마다 새로 만들지 않도록)
    static readonly Dictionary<ulong, IntPtr> serviceCache = new();

    [DllImport("/System/Library/Frameworks/IOKit.framework/IOKit")]
    static extern int IORegistryEntryGetRegistryEntryID(uint entry, out ulong id);

    // IOService 트리를 처음부터 끝까지 훑으면서,
    // 화면 정보(DisplayAttributes)를 가진 항목 바로 뒤에 나오는 외부(External) DCPAVServiceProxy 를 그 화면의 DDC 통로로 짝짓는다.
    static List<AvEntry> ScanAvServices()
    {
        var list = new List<AvEntry>();
        if (IOKit.IORegistryCreateIterator(IOKit.MainPort, IOKit.CStr("IOService"), IOKit.IterateRecursively, out uint it) != 0) return list;
        AvEntry pending = null;
        try
        {
            uint entry;
            while ((entry = IOKit.IOIteratorNext(it)) != 0)
            {
                try
                {
                    IntPtr attrs = IOKit.Property(entry, "DisplayAttributes");
                    if (attrs != IntPtr.Zero)
                    {
                        try
                        {
                            IntPtr product = CF.DictGet(attrs, "ProductAttributes");
                            pending = new AvEntry
                            {
                                ProductName = CF.ToStr(CF.DictGet(product, "ProductName")) ?? "",
                                ProductId = CF.ToLong(CF.DictGet(product, "ProductID")) ?? -1,
                                VendorId = CF.ToLong(CF.DictGet(product, "LegacyManufacturerID")) ?? -1
                            };
                        }
                        finally { CF.CFRelease(attrs); }
                    }

                    if (IOKit.ClassName(entry) != "DCPAVServiceProxy") continue;
                    var owner = pending;
                    pending = null;

                    IntPtr loc = IOKit.Property(entry, "Location");
                    string location = CF.ToStr(loc);
                    if (loc != IntPtr.Zero) CF.CFRelease(loc);
                    if (location != "External") continue;   // 내장 화면 통로는 건너뜀

                    IORegistryEntryGetRegistryEntryID(entry, out ulong id);
                    lock (serviceCache)
                    {
                        if (!serviceCache.TryGetValue(id, out IntPtr svc) || svc == IntPtr.Zero)
                        {
                            svc = IOKit.IOAVServiceCreateWithService(IntPtr.Zero, entry);
                            if (svc != IntPtr.Zero) serviceCache[id] = svc;
                        }
                        if (svc == IntPtr.Zero) continue;
                        var e = owner ?? new AvEntry();
                        e.Service = svc;
                        list.Add(e);
                    }
                }
                finally { IOKit.IOObjectRelease(entry); }
            }
        }
        finally { IOKit.IOObjectRelease(it); }
        return list;
    }

    public Dictionary<int, SideMonitor> FindSideMonitors()
    {
        var result = new Dictionary<int, SideMonitor>();
        List<AvEntry> av;
        try { av = ScanAvServices(); } catch { return result; }

        var displays = CG.ActiveDisplays();
        uint builtin = displays.FirstOrDefault(d => CG.CGDisplayIsBuiltin(d) != 0);
        var externals = displays.Where(d => CG.CGDisplayIsBuiltin(d) == 0)
                                .Select(d => new { Id = d, Bounds = CG.CGDisplayBounds(d), Model = (long)CG.CGDisplayModelNumber(d), Vendor = (long)CG.CGDisplayVendorNumber(d) })
                                .OrderBy(d => d.Bounds.X)
                                .ToList();

        // 화면 ↔ DDC 통로 짝짓기 — 추측으로 짝짓지 않는다 (잘못 짝지으면 왼쪽 끄기가 오른쪽으로 간다, Codex 검토 2번)
        //   1) 제품 번호(+제조사 번호)가 맞는 통로가 딱 하나일 때만 짝짓기 (같은 모델 두 대처럼 애매하면 건너뜀)
        //   2) 그래도 남은 화면과 통로가 정확히 하나씩이면 그 둘을 짝짓기
        //   나머지는 짝짓지 않는다 → 화면에는 '연결 안 됨'
        var unused = new List<AvEntry>(av);
        var pairs = new List<(double CenterX, AvEntry Av)>();
        var left = externals.ToList();
        foreach (var d in externals)
        {
            var hits = unused.Where(a => a.ProductId == d.Model && (a.VendorId < 0 || a.VendorId == d.Vendor)).ToList();
            if (hits.Count != 1) continue;
            unused.Remove(hits[0]);
            left.Remove(d);
            pairs.Add((d.Bounds.X + d.Bounds.Width / 2, hits[0]));
        }
        if (left.Count == 1 && unused.Count == 1)
            pairs.Add((left[0].Bounds.X + left[0].Bounds.Width / 2, unused[0]));

        // 왼쪽·오른쪽: 노트북 화면 가운데를 기준으로. 노트북 화면이 꺼져 있으면 왼쪽부터 1, 2
        double? center = null;
        if (builtin != 0) { var b = CG.CGDisplayBounds(builtin); center = b.X + b.Width / 2; }
        var ordered = pairs.OrderBy(p => p.CenterX).ToList();
        for (int i = 0; i < ordered.Count && result.Count < 2; i++)
        {
            int side = center.HasValue ? (ordered[i].CenterX < center.Value ? 1 : 2) : i + 1;
            if (result.ContainsKey(side)) side = side == 1 ? 2 : 1;   // 같은 쪽에 두 대면 하나를 반대쪽으로
            if (result.ContainsKey(side)) continue;
            var a = ordered[i].Av;
            result[side] = new SideMonitor { Side = side, Model = a.ProductName.Length > 0 ? a.ProductName : "외부 모니터", Handle = a.Service };
        }
        return result;
    }

    // ================= DDC/CI =================

    static byte Checksum(byte[] data, int count)
    {
        byte c = 0x6E ^ 0x51;
        for (int i = 0; i < count; i++) c ^= data[i];
        return c;
    }

    static bool DdcWrite(IntPtr svc, byte code, int value)
    {
        var d = new byte[6];
        d[0] = 0x84; d[1] = 0x03; d[2] = code; d[3] = (byte)(value >> 8); d[4] = (byte)value;
        d[5] = Checksum(d, 5);
        lock (ddcLock)
        {
            for (int i = 0; i < 3; i++)
            {
                if (IOKit.IOAVServiceWriteI2C(svc, DdcChip, DdcData, d, 6) == 0) { Thread.Sleep(50); return true; }
                Thread.Sleep(100);
            }
        }
        return false;
    }

    static int DdcRead(IntPtr svc, byte code)
    {
        var q = new byte[4];
        q[0] = 0x82; q[1] = 0x01; q[2] = code;
        q[3] = Checksum(q, 3);
        lock (ddcLock)
        {
            for (int attempt = 0; attempt < 3; attempt++)
            {
                if (IOKit.IOAVServiceWriteI2C(svc, DdcChip, DdcData, q, 4) != 0) { Thread.Sleep(100); continue; }
                Thread.Sleep(50);   // 모니터가 답을 준비할 시간
                var r = new byte[12];
                if (IOKit.IOAVServiceReadI2C(svc, DdcChip, DdcData, r, 12) != 0) { Thread.Sleep(100); continue; }
                // 답: … 0x02(VCP 답) 결과(0=성공) 코드 종류 최대H 최대L 현재H 현재L …
                for (int i = 0; i + 7 < r.Length; i++)
                    if (r[i] == 0x02 && r[i + 1] == 0x00 && r[i + 2] == code)
                        return r[i + 6] << 8 | r[i + 7];
                Thread.Sleep(100);
            }
        }
        return -1;
    }

    static IntPtr Svc(SideMonitor m) => m.Handle is IntPtr p ? p : IntPtr.Zero;

    public int ReadPower(SideMonitor m) => Svc(m) == IntPtr.Zero ? -1 : DdcRead(Svc(m), VcpPower);
    // 끄기는 대기(04)만 쓴다. 05 는 DDC 로 다시 켤 수 없는 모델이 있다.
    public bool SetPower(SideMonitor m, bool on) => Svc(m) != IntPtr.Zero && DdcWrite(Svc(m), VcpPower, on ? 1 : 4);
    public int ReadBrightness(SideMonitor m) => Svc(m) == IntPtr.Zero ? -1 : DdcRead(Svc(m), VcpBrightness);
    public bool SetBrightness(SideMonitor m, int v) => Svc(m) != IntPtr.Zero && DdcWrite(Svc(m), VcpBrightness, Math.Clamp(v, 0, 100));

    // ================= 노트북 화면 =================

    static uint BuiltinDisplay() => CG.ActiveDisplays().FirstOrDefault(d => CG.CGDisplayIsBuiltin(d) != 0);

    public int ReadLaptopBrightness()
    {
        try
        {
            uint d = BuiltinDisplay();
            if (d == 0 || DisplayServices.DisplayServicesGetBrightness(d, out float b) != 0) return -1;
            return (int)Math.Round(b * 100);
        }
        catch { return -1; }
    }

    public bool SetLaptopBrightness(int v)
    {
        try
        {
            uint d = BuiltinDisplay();
            return d != 0 && DisplayServices.DisplayServicesSetBrightness(d, Math.Clamp(v, 0, 100) / 100f) == 0;
        }
        catch { return false; }
    }

    // ================= 소리 =================

    static uint DefaultDevice()
    {
        var d = CoreAudio.Get(CoreAudio.SystemObject, CoreAudio.DefaultOutput, CoreAudio.Global);
        return d != null && d.Length >= 4 ? BitConverter.ToUInt32(d, 0) : 0;
    }

    // 전체 음량이 없는 장치는 왼쪽·오른쪽 채널(1, 2)로 다룬다
    static uint[] VolumeElements(uint dev)
    {
        if (CoreAudio.Has(dev, CoreAudio.Volume, CoreAudio.Output, 0)) return new uint[] { 0 };
        return new uint[] { 1, 2 }.Where(ch => CoreAudio.Has(dev, CoreAudio.Volume, CoreAudio.Output, ch)).ToArray();
    }

    public int GetVolume()
    {
        try
        {
            uint dev = DefaultDevice();
            var els = VolumeElements(dev);
            if (dev == 0 || els.Length == 0) return -1;
            float sum = 0;
            foreach (var el in els)
            {
                var d = CoreAudio.Get(dev, CoreAudio.Volume, CoreAudio.Output, el);
                if (d == null) return -1;
                sum += BitConverter.ToSingle(d, 0);
            }
            return (int)Math.Round(sum / els.Length * 100);
        }
        catch { return -1; }
    }

    public bool SetVolume(int v)
    {
        try
        {
            uint dev = DefaultDevice();
            var els = VolumeElements(dev);
            if (dev == 0 || els.Length == 0) return false;
            var data = BitConverter.GetBytes(Math.Clamp(v, 0, 100) / 100f);
            bool ok = true;
            foreach (var el in els) ok &= CoreAudio.Set(dev, CoreAudio.Volume, CoreAudio.Output, data, el);
            return ok;
        }
        catch { return false; }
    }

    public bool GetMute()
    {
        try
        {
            var d = CoreAudio.Get(DefaultDevice(), CoreAudio.Mute, CoreAudio.Output);
            return d != null && d.Length >= 4 && BitConverter.ToUInt32(d, 0) != 0;
        }
        catch { return false; }
    }

    public bool SetMute(bool mute)
    {
        try
        {
            uint dev = DefaultDevice();
            return dev != 0 && CoreAudio.Has(dev, CoreAudio.Mute, CoreAudio.Output) &&
                   CoreAudio.Set(dev, CoreAudio.Mute, CoreAudio.Output, BitConverter.GetBytes(mute ? 1u : 0u));
        }
        catch { return false; }
    }

    public List<OutputDevice> ListOutputs(Dictionary<int, SideMonitor> sides)
    {
        var list = new List<OutputDevice>();
        try
        {
            var all = CoreAudio.Get(CoreAudio.SystemObject, CoreAudio.Devices, CoreAudio.Global);
            if (all == null) return list;
            uint def = DefaultDevice();
            for (int i = 0; i + 4 <= all.Length; i += 4)
            {
                uint dev = BitConverter.ToUInt32(all, i);
                var streams = CoreAudio.Get(dev, CoreAudio.Streams, CoreAudio.Output);
                if (streams == null || streams.Length == 0) continue;   // 출력이 없는 장치(마이크 등)

                string name = "";
                var n = CoreAudio.Get(dev, CoreAudio.Name, CoreAudio.Global);
                if (n != null && n.Length >= IntPtr.Size)
                {
                    IntPtr cf = IntPtr.Size == 8 ? (IntPtr)BitConverter.ToInt64(n, 0) : (IntPtr)BitConverter.ToInt32(n, 0);
                    name = CF.ToStr(cf) ?? "";
                    if (cf != IntPtr.Zero) CF.CFRelease(cf);
                }
                var t = CoreAudio.Get(dev, CoreAudio.Transport, CoreAudio.Global);
                bool builtIn = t != null && t.Length >= 4 && BitConverter.ToUInt32(t, 0) == CoreAudio.TransportBuiltIn;

                int side = 0;
                foreach (var kv in sides)
                {
                    string model = kv.Value.Model ?? "";
                    if (model.Length > 0 && name.Length > 0 &&
                        (name.Contains(model, StringComparison.OrdinalIgnoreCase) || model.Contains(name, StringComparison.OrdinalIgnoreCase)))
                    { side = kv.Key; break; }
                }
                list.Add(new OutputDevice { Id = dev.ToString(), Name = name, IsDefault = dev == def, IsBuiltIn = builtIn && side == 0, Side = side });
            }
        }
        catch { }
        return list;
    }

    // 기본 출력과 알림음 출력을 함께 바꾼다 (Windows 판이 두 역할을 함께 바꾸는 것과 같음)
    public bool SetDefaultOutput(string id)
    {
        try
        {
            var data = BitConverter.GetBytes(uint.Parse(id));
            bool ok = CoreAudio.Set(CoreAudio.SystemObject, CoreAudio.DefaultOutput, CoreAudio.Global, data);
            CoreAudio.Set(CoreAudio.SystemObject, CoreAudio.DefaultSystemOutput, CoreAudio.Global, data);
            return ok;
        }
        catch { return false; }
    }

    // ================= 잠자기 =================

    public bool Sleep()
    {
        try
        {
            using var p = Process.Start(new ProcessStartInfo("/usr/bin/pmset", "sleepnow") { UseShellExecute = false, CreateNoWindow = true });
            p.WaitForExit(5000);
            return p.ExitCode == 0;
        }
        catch { return false; }
    }
}
