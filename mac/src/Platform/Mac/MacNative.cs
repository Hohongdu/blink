// macOS 시스템 기능 선언 (P/Invoke). Apple Silicon 기준.
//   CoreFoundation : 문자열·숫자·사전 값 읽기
//   IOKit          : 모니터 찾기 + DDC/CI (IOAVService* 는 Apple 비공개 함수지만 MonitorControl·m1ddc 등이 쓰는 방법)
//   CoreGraphics   : 화면 목록·위치·내장 화면 여부
//   DisplayServices: 노트북(내장) 화면 밝기 (비공개 프레임워크)
//   CoreAudio      : 음량·음소거·출력 장치
using System.Runtime.InteropServices;
using System.Text;

namespace Kkambbagi.Platform.Mac;

static class CF
{
    const string Lib = "/System/Library/Frameworks/CoreFoundation.framework/CoreFoundation";
    public const uint UTF8 = 0x08000100;
    public const int NumberSInt64 = 4;
    public const int NumberFloat64 = 13;

    [DllImport(Lib)] public static extern IntPtr CFStringCreateWithCString(IntPtr alloc, byte[] cStr, uint encoding);
    [DllImport(Lib)] public static extern void CFRelease(IntPtr cf);
    [DllImport(Lib)] public static extern nuint CFGetTypeID(IntPtr cf);
    [DllImport(Lib)] public static extern nuint CFStringGetTypeID();
    [DllImport(Lib)] public static extern nuint CFNumberGetTypeID();
    [DllImport(Lib)] public static extern nuint CFDictionaryGetTypeID();
    [DllImport(Lib)] public static extern IntPtr CFDictionaryGetValue(IntPtr dict, IntPtr key);
    [DllImport(Lib)] public static extern nint CFStringGetLength(IntPtr s);
    [DllImport(Lib)] [return: MarshalAs(UnmanagedType.U1)]
    public static extern bool CFStringGetCString(IntPtr s, byte[] buffer, nint size, uint encoding);
    [DllImport(Lib)] [return: MarshalAs(UnmanagedType.U1)]
    public static extern bool CFNumberGetValue(IntPtr number, int type, out long value);

    // 사용 후 CFRelease 해야 하는 CFString 을 만든다
    public static IntPtr Str(string s) => CFStringCreateWithCString(IntPtr.Zero, Encoding.UTF8.GetBytes(s + "\0"), UTF8);

    public static string ToStr(IntPtr cf)
    {
        if (cf == IntPtr.Zero || CFGetTypeID(cf) != CFStringGetTypeID()) return null;
        nint len = CFStringGetLength(cf) * 4 + 1;
        var buf = new byte[len];
        if (!CFStringGetCString(cf, buf, len, UTF8)) return null;
        int end = Array.IndexOf(buf, (byte)0);
        return Encoding.UTF8.GetString(buf, 0, end < 0 ? buf.Length : end);
    }

    public static long? ToLong(IntPtr cf)
    {
        if (cf == IntPtr.Zero || CFGetTypeID(cf) != CFNumberGetTypeID()) return null;
        return CFNumberGetValue(cf, NumberSInt64, out long v) ? v : null;
    }

    public static IntPtr DictGet(IntPtr dict, string key)
    {
        if (dict == IntPtr.Zero || CFGetTypeID(dict) != CFDictionaryGetTypeID()) return IntPtr.Zero;
        IntPtr k = Str(key);
        try { return CFDictionaryGetValue(dict, k); }
        finally { CFRelease(k); }
    }
}

static class IOKit
{
    const string Lib = "/System/Library/Frameworks/IOKit.framework/IOKit";
    public const uint MainPort = 0;                 // kIOMainPortDefault
    public const uint IterateRecursively = 1;       // kIORegistryIterateRecursively

    [DllImport(Lib)] public static extern int IORegistryCreateIterator(uint mainPort, byte[] plane, uint options, out uint iterator);
    [DllImport(Lib)] public static extern uint IOIteratorNext(uint iterator);
    [DllImport(Lib)] public static extern int IOObjectRelease(uint obj);
    [DllImport(Lib)] public static extern int IOObjectGetClass(uint obj, byte[] className);   // io_name_t = char[128]
    [DllImport(Lib)] public static extern IntPtr IORegistryEntryCreateCFProperty(uint entry, IntPtr key, IntPtr allocator, uint options);

    // Apple Silicon 외부 모니터 DDC/CI 통로
    [DllImport(Lib)] public static extern IntPtr IOAVServiceCreateWithService(IntPtr allocator, uint service);
    [DllImport(Lib)] public static extern int IOAVServiceReadI2C(IntPtr service, uint chipAddress, uint offset, byte[] buffer, uint size);
    [DllImport(Lib)] public static extern int IOAVServiceWriteI2C(IntPtr service, uint chipAddress, uint dataAddress, byte[] buffer, uint size);

    public static string ClassName(uint entry)
    {
        var buf = new byte[128];
        if (IOObjectGetClass(entry, buf) != 0) return "";
        int end = Array.IndexOf(buf, (byte)0);
        return Encoding.UTF8.GetString(buf, 0, end < 0 ? buf.Length : end);
    }

    // 속성 하나를 읽는다. 돌려준 값은 CFRelease 해야 한다.
    public static IntPtr Property(uint entry, string key)
    {
        IntPtr k = CF.Str(key);
        try { return IORegistryEntryCreateCFProperty(entry, k, IntPtr.Zero, 0); }
        finally { CF.CFRelease(k); }
    }

    public static byte[] CStr(string s) => Encoding.UTF8.GetBytes(s + "\0");
}

[StructLayout(LayoutKind.Sequential)]
struct CGRect { public double X, Y, Width, Height; }

static class CG
{
    const string Lib = "/System/Library/Frameworks/CoreGraphics.framework/CoreGraphics";
    [DllImport(Lib)] public static extern int CGGetActiveDisplayList(uint maxDisplays, uint[] displays, out uint count);
    [DllImport(Lib)] public static extern int CGDisplayIsBuiltin(uint display);
    [DllImport(Lib)] public static extern CGRect CGDisplayBounds(uint display);
    [DllImport(Lib)] public static extern uint CGDisplayModelNumber(uint display);
    [DllImport(Lib)] public static extern uint CGDisplayVendorNumber(uint display);

    public static uint[] ActiveDisplays()
    {
        var ids = new uint[16];
        return CGGetActiveDisplayList(16, ids, out uint n) == 0 ? ids.Take((int)n).ToArray() : Array.Empty<uint>();
    }
}

static class DisplayServices
{
    const string Lib = "/System/Library/PrivateFrameworks/DisplayServices.framework/DisplayServices";
    [DllImport(Lib)] public static extern int DisplayServicesGetBrightness(uint display, out float brightness);
    [DllImport(Lib)] public static extern int DisplayServicesSetBrightness(uint display, float brightness);
}

[StructLayout(LayoutKind.Sequential)]
struct AudioAddress
{
    public uint Selector, Scope, Element;
    public AudioAddress(uint selector, uint scope, uint element = 0) { Selector = selector; Scope = scope; Element = element; }
}

static class CoreAudio
{
    const string Lib = "/System/Library/Frameworks/CoreAudio.framework/CoreAudio";
    public const uint SystemObject = 1;

    // 네 글자 코드 → 숫자 ('dOut' 등)
    public static uint Code(string s) => (uint)(s[0] << 24 | s[1] << 16 | s[2] << 8 | s[3]);
    public static readonly uint Global = Code("glob"), Output = Code("outp");
    public static readonly uint Devices = Code("dev#"), DefaultOutput = Code("dOut"), DefaultSystemOutput = Code("sOut");
    public static readonly uint Name = Code("lnam"), Streams = Code("stm#"), Transport = Code("tran");
    public static readonly uint Volume = Code("volm"), Mute = Code("mute");
    public static readonly uint TransportBuiltIn = Code("bltn");

    [DllImport(Lib)] [return: MarshalAs(UnmanagedType.U1)]
    public static extern bool AudioObjectHasProperty(uint obj, ref AudioAddress address);
    [DllImport(Lib)] public static extern int AudioObjectGetPropertyDataSize(uint obj, ref AudioAddress address, uint qualifierSize, IntPtr qualifier, out uint size);
    [DllImport(Lib)] public static extern int AudioObjectGetPropertyData(uint obj, ref AudioAddress address, uint qualifierSize, IntPtr qualifier, ref uint size, byte[] data);
    [DllImport(Lib)] public static extern int AudioObjectSetPropertyData(uint obj, ref AudioAddress address, uint qualifierSize, IntPtr qualifier, uint size, byte[] data);

    public static bool Has(uint obj, uint selector, uint scope, uint element = 0)
    {
        var a = new AudioAddress(selector, scope, element);
        return AudioObjectHasProperty(obj, ref a);
    }

    public static byte[] Get(uint obj, uint selector, uint scope, uint element = 0)
    {
        var a = new AudioAddress(selector, scope, element);
        if (AudioObjectGetPropertyDataSize(obj, ref a, 0, IntPtr.Zero, out uint size) != 0) return null;
        var data = new byte[size];
        return AudioObjectGetPropertyData(obj, ref a, 0, IntPtr.Zero, ref size, data) == 0 ? data : null;
    }

    public static bool Set(uint obj, uint selector, uint scope, byte[] data, uint element = 0)
    {
        var a = new AudioAddress(selector, scope, element);
        return AudioObjectSetPropertyData(obj, ref a, 0, IntPtr.Zero, (uint)data.Length, data) == 0;
    }
}
