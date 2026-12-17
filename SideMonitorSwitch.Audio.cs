// 깜빡이 소리: Windows 출력 장치 목록, 기본 출력 바꾸기, 음량 (Core Audio COM)
// 다른 파일에 의존하지 않도록 이 파일만으로 완결되게 둔다.
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace SideMonitorSwitch
{
    public class AudioDevice
    {
        public string Id;
        public string Name;
        public bool IsDefault;
    }

    public static class AudioControl
    {
        const int eRender = 0;
        const int DEVICE_STATE_ACTIVE = 1;
        const int CLSCTX_ALL = 23;
        // 역할: 0 = 일반(eConsole), 1 = 멀티미디어, 2 = 통화. 출력 변경은 앞의 두 가지를 함께 바꾼다.
        const int eConsole = 0, eMultimedia = 1;

        static readonly Guid IID_IAudioEndpointVolume = new Guid("5CDF2C82-841E-4546-9722-0CF74078229A");
        static PROPERTYKEY PKEY_Device_FriendlyName = new PROPERTYKEY(new Guid("a45c254e-df1c-4efd-8020-67d146a850e0"), 14);

        // ---------- 공개 기능 ----------

        public static List<AudioDevice> ListOutputs()
        {
            var list = new List<AudioDevice>();
            var en = CreateEnumerator();
            try
            {
                string defId = DefaultId(en);
                IMMDeviceCollection col;
                Check(en.EnumAudioEndpoints(eRender, DEVICE_STATE_ACTIVE, out col));
                uint count;
                Check(col.GetCount(out count));
                for (uint i = 0; i < count; i++)
                {
                    IMMDevice dev;
                    if (col.Item(i, out dev) != 0) continue;
                    try
                    {
                        string id;
                        dev.GetId(out id);
                        list.Add(new AudioDevice { Id = id, Name = FriendlyName(dev) ?? id, IsDefault = id == defId });
                    }
                    finally { Marshal.ReleaseComObject(dev); }
                }
                Marshal.ReleaseComObject(col);
            }
            finally { Marshal.ReleaseComObject(en); }
            return list;
        }

        // 기본 출력 장치 음량 0~100, 실패하면 -1
        public static int GetVolume()
        {
            int result = -1;
            WithDefaultVolume(delegate (IAudioEndpointVolume v)
            {
                float level;
                if (v.GetMasterVolumeLevelScalar(out level) == 0) result = (int)Math.Round(level * 100);
            });
            return result;
        }

        public static bool SetVolume(int percent)
        {
            bool ok = false;
            float level = Math.Max(0, Math.Min(100, percent)) / 100f;
            WithDefaultVolume(delegate (IAudioEndpointVolume v)
            {
                Guid ctx = Guid.Empty;
                ok = v.SetMasterVolumeLevelScalar(level, ref ctx) >= 0;   // S_FALSE(같은 값)도 성공
            });
            return ok;
        }

        public static bool GetMute()
        {
            bool mute;
            TryGetMute(out mute);
            return mute;
        }

        // 읽기에 성공했는지도 함께 돌려준다 (V_2.19): GetMute 는 실패해도 false(풀림)라 '못 읽음' 과 구분할 수 없다
        public static bool TryGetMute(out bool mute)
        {
            bool ok = false, value = false;
            WithDefaultVolume(delegate (IAudioEndpointVolume v) { bool m; if (v.GetMute(out m) == 0) { value = m; ok = true; } });
            mute = value;
            return ok;
        }

        // 기본 출력의 음소거를 읽고 **같은 장치**에 반대로 쓴다 (V_2.19, CodeRabbit #22 지적):
        // 읽기 · 쓰기를 따로 부르면 그 사이 기본 출력이 바뀔 때 A 를 읽고 B 에 쓸 수 있다.
        // read = 읽기 성공, muted = 성공했으면 바뀐 뒤 상태 · 실패했으면 읽은 상태. 돌려주는 값 = 쓰기 성공.
        public static bool ToggleMute(out bool read, out bool muted)
        {
            bool gotIt = false, wrote = false, state = false;
            WithDefaultVolume(delegate (IAudioEndpointVolume v)
            {
                bool m;
                if (v.GetMute(out m) != 0) return;
                gotIt = true;
                state = m;
                Guid ctx = Guid.Empty;
                if (v.SetMute(!m, ref ctx) >= 0) { wrote = true; state = !m; }
            });
            read = gotIt;
            muted = state;
            return wrote;
        }

        public static bool SetMute(bool mute)
        {
            bool ok = false;
            // 이미 그 상태면 Windows 가 S_FALSE(1, '바뀐 것 없음')를 돌려준다 → 실패가 아니라 성공 (V_1.7)
            WithDefaultVolume(delegate (IAudioEndpointVolume v) { Guid ctx = Guid.Empty; ok = v.SetMute(mute, ref ctx) >= 0; });
            return ok;
        }

        // 기본 출력 장치 바꾸기. Windows 설정의 "출력 장치 선택"과 같은 일을 한다.
        // 공식 문서에 없는 IPolicyConfig 인터페이스를 쓰지만 Windows 7부터 11까지 같은 방식으로 동작한다.
        public static bool SetDefaultOutput(string deviceId)
        {
            object obj = null;
            try
            {
                obj = Activator.CreateInstance(Type.GetTypeFromCLSID(new Guid("870af99c-171d-4f9e-af0d-e63df40c2bc9")));
                var policy = (IPolicyConfig)obj;
                return policy.SetDefaultEndpoint(deviceId, eConsole) == 0
                     & policy.SetDefaultEndpoint(deviceId, eMultimedia) == 0;
            }
            catch { return false; }
            finally { if (obj != null) Marshal.ReleaseComObject(obj); }
        }

        // ---------- 내부 ----------

        static IMMDeviceEnumerator CreateEnumerator()
        {
            return (IMMDeviceEnumerator)Activator.CreateInstance(Type.GetTypeFromCLSID(new Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")));
        }

        static string DefaultId(IMMDeviceEnumerator en)
        {
            IMMDevice dev;
            if (en.GetDefaultAudioEndpoint(eRender, eMultimedia, out dev) != 0 || dev == null) return null;
            try { string id; dev.GetId(out id); return id; }
            finally { Marshal.ReleaseComObject(dev); }
        }

        static void WithDefaultVolume(Action<IAudioEndpointVolume> action)
        {
            IMMDeviceEnumerator en = null;
            IMMDevice dev = null;
            object vol = null;
            try
            {
                en = CreateEnumerator();
                if (en.GetDefaultAudioEndpoint(eRender, eMultimedia, out dev) != 0 || dev == null) return;
                Guid iid = IID_IAudioEndpointVolume;
                if (dev.Activate(ref iid, CLSCTX_ALL, IntPtr.Zero, out vol) != 0 || vol == null) return;
                action((IAudioEndpointVolume)vol);
            }
            catch { }
            finally
            {
                if (vol != null) Marshal.ReleaseComObject(vol);
                if (dev != null) Marshal.ReleaseComObject(dev);
                if (en != null) Marshal.ReleaseComObject(en);
            }
        }

        static string FriendlyName(IMMDevice dev)
        {
            IPropertyStore store;
            if (dev.OpenPropertyStore(0 /* STGM_READ */, out store) != 0 || store == null) return null;
            try
            {
                PROPVARIANT pv;
                if (store.GetValue(ref PKEY_Device_FriendlyName, out pv) != 0) return null;
                try { return pv.vt == 31 /* VT_LPWSTR */ ? Marshal.PtrToStringUni(pv.p) : null; }
                finally { PropVariantClear(ref pv); }
            }
            finally { Marshal.ReleaseComObject(store); }
        }

        static void Check(int hr) { if (hr != 0) Marshal.ThrowExceptionForHR(hr); }

        [DllImport("ole32.dll")] static extern int PropVariantClear(ref PROPVARIANT pv);

        [StructLayout(LayoutKind.Sequential)]
        struct PROPERTYKEY
        {
            public Guid fmtid; public int pid;
            public PROPERTYKEY(Guid f, int p) { fmtid = f; pid = p; }
        }

        [StructLayout(LayoutKind.Sequential)]
        struct PROPVARIANT
        {
            public ushort vt; public ushort r1, r2, r3;
            public IntPtr p; public IntPtr p2;
        }

        [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IMMDeviceEnumerator
        {
            [PreserveSig] int EnumAudioEndpoints(int dataFlow, int stateMask, out IMMDeviceCollection devices);
            [PreserveSig] int GetDefaultAudioEndpoint(int dataFlow, int role, out IMMDevice endpoint);
            [PreserveSig] int GetDevice([MarshalAs(UnmanagedType.LPWStr)] string id, out IMMDevice device);
            [PreserveSig] int RegisterEndpointNotificationCallback(IntPtr client);
            [PreserveSig] int UnregisterEndpointNotificationCallback(IntPtr client);
        }

        [ComImport, Guid("0BD7A1BE-7A1A-44DB-8397-CC5392387B5E"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IMMDeviceCollection
        {
            [PreserveSig] int GetCount(out uint count);
            [PreserveSig] int Item(uint index, out IMMDevice device);
        }

        [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IMMDevice
        {
            [PreserveSig] int Activate(ref Guid iid, int clsCtx, IntPtr activationParams, [MarshalAs(UnmanagedType.IUnknown)] out object iface);
            [PreserveSig] int OpenPropertyStore(int stgmAccess, out IPropertyStore properties);
            [PreserveSig] int GetId([MarshalAs(UnmanagedType.LPWStr)] out string id);
            [PreserveSig] int GetState(out int state);
        }

        [ComImport, Guid("886d8eeb-8cf2-4446-8d02-cdba1dbdcf99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IPropertyStore
        {
            [PreserveSig] int GetCount(out int count);
            [PreserveSig] int GetAt(int index, out PROPERTYKEY key);
            [PreserveSig] int GetValue(ref PROPERTYKEY key, out PROPVARIANT value);
            [PreserveSig] int SetValue(ref PROPERTYKEY key, ref PROPVARIANT value);
            [PreserveSig] int Commit();
        }

        [ComImport, Guid("5CDF2C82-841E-4546-9722-0CF74078229A"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IAudioEndpointVolume
        {
            [PreserveSig] int RegisterControlChangeNotify(IntPtr notify);
            [PreserveSig] int UnregisterControlChangeNotify(IntPtr notify);
            [PreserveSig] int GetChannelCount(out uint count);
            [PreserveSig] int SetMasterVolumeLevel(float levelDB, ref Guid ctx);
            [PreserveSig] int SetMasterVolumeLevelScalar(float level, ref Guid ctx);
            [PreserveSig] int GetMasterVolumeLevel(out float levelDB);
            [PreserveSig] int GetMasterVolumeLevelScalar(out float level);
            [PreserveSig] int SetChannelVolumeLevel(uint channel, float levelDB, ref Guid ctx);
            [PreserveSig] int SetChannelVolumeLevelScalar(uint channel, float level, ref Guid ctx);
            [PreserveSig] int GetChannelVolumeLevel(uint channel, out float levelDB);
            [PreserveSig] int GetChannelVolumeLevelScalar(uint channel, out float level);
            [PreserveSig] int SetMute([MarshalAs(UnmanagedType.Bool)] bool mute, ref Guid ctx);
            [PreserveSig] int GetMute([MarshalAs(UnmanagedType.Bool)] out bool mute);
        }

        [ComImport, Guid("f8679f50-850a-41cf-9c72-430f290290c8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IPolicyConfig
        {
            [PreserveSig] int GetMixFormat(string id, IntPtr format);
            [PreserveSig] int GetDeviceFormat(string id, int def, IntPtr format);
            [PreserveSig] int ResetDeviceFormat(string id);
            [PreserveSig] int SetDeviceFormat(string id, IntPtr endpointFormat, IntPtr mixFormat);
            [PreserveSig] int GetProcessingPeriod(string id, int def, IntPtr defaultPeriod, IntPtr minPeriod);
            [PreserveSig] int SetProcessingPeriod(string id, IntPtr period);
            [PreserveSig] int GetShareMode(string id, IntPtr mode);
            [PreserveSig] int SetShareMode(string id, IntPtr mode);
            [PreserveSig] int GetPropertyValue(string id, IntPtr key, IntPtr value);
            [PreserveSig] int SetPropertyValue(string id, IntPtr key, IntPtr value);
            [PreserveSig] int SetDefaultEndpoint([MarshalAs(UnmanagedType.LPWStr)] string id, int role);
            [PreserveSig] int SetEndpointVisibility(string id, int visible);
        }
    }
}
