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
        const int E_NOTFOUND = unchecked((int)0x80070490);   // 기본 출력이 없음 (출력 장치가 하나도 없을 때)
        // 역할: 0 = 일반(eConsole), 1 = 멀티미디어, 2 = 통화. 출력 변경은 앞의 두 가지를 함께 바꾼다.
        const int eConsole = 0, eMultimedia = 1;

        static readonly Guid IID_IAudioEndpointVolume = new Guid("5CDF2C82-841E-4546-9722-0CF74078229A");
        // 깜빡이가 음량 · 음소거를 쓸 때 붙이는 꼬리표 (V_3.1). 알림에 이 값이 있으면 내가 바꾼 것이라 다시 읽지 않는다.
        // 실행할 때마다 새로 만든다 → 명령줄 '깜빡이.exe vol' 은 다른 프로세스라 바깥 변경으로 알아본다.
        static readonly Guid OwnChange = Guid.NewGuid();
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
                Guid ctx = OwnChange;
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
                Guid ctx = OwnChange;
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
            WithDefaultVolume(delegate (IAudioEndpointVolume v) { Guid ctx = OwnChange; ok = v.SetMute(mute, ref ctx) >= 0; });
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

        // ---------- 바뀜 알림 (V_3.1) ----------

        // 바깥(Windows 음량 키 · 설정 · 다른 앱)에서 소리가 바뀌면 알려 준다.
        //   volumeChanged  = 기본 출력의 음량 · 음소거가 바뀜 (내가 바꾼 것은 빼고)
        //   outputsChanged = 기본 출력이 바뀌었거나 출력 장치가 생기고 사라짐 → 받은 쪽은 Follow() 로 새 기본 출력을 따라간다
        // 두 알림은 Windows 의 다른 스레드에서 온다. 그 안에서 기다리거나 Core Audio 를 부르면 멈출 수 있으므로
        // '다시 읽기' 를 줄 세우는 일만 해야 한다. 만들기 · Follow · Dispose 는 장치 서비스의 작업 스레드 하나에서만 부른다.
        public sealed class Watcher : IDisposable
        {
            readonly IMMDeviceEnumerator en;
            readonly DeviceEvents deviceEvents;
            readonly VolumeEvents volumeEvents;
            IAudioEndpointVolume vol;    // 지금 듣고 있는 출력
            string volId;

            public Watcher(Action volumeChanged, Action outputsChanged)
            {
                deviceEvents = new DeviceEvents(outputsChanged);
                volumeEvents = new VolumeEvents(volumeChanged);
                en = CreateEnumerator();
                try
                {
                    Check(en.RegisterEndpointNotificationCallback(deviceEvents));
                }
                catch { Marshal.ReleaseComObject(en); throw; }
            }

            // 지금 듣고 있는 출력 장치 (없으면 null)
            public string DeviceId { get { return volId; } }

            // 지금 기본 출력의 음량을 듣는다. 이미 그 장치면 그대로 둔다. (만든 뒤 한 번 부른다)
            // 돌려주는 값: 듣고 있거나 들을 출력이 없으면 true, 출력은 있는데 듣지 못하면 false → 부른 쪽이 조금 뒤 다시 부른다.
            public bool Follow()
            {
                IMMDevice dev = null;
                object o = null;
                try
                {
                    string id = null;
                    int hr = en.GetDefaultAudioEndpoint(eRender, eMultimedia, out dev);
                    if (hr == 0 && dev != null) dev.GetId(out id);
                    if (id != null && id == volId) return true;
                    Leave();
                    if (id == null) return hr == E_NOTFOUND;
                    Guid iid = IID_IAudioEndpointVolume;
                    if (dev.Activate(ref iid, CLSCTX_ALL, IntPtr.Zero, out o) != 0 || o == null) return false;
                    var v = (IAudioEndpointVolume)o;
                    if (v.RegisterControlChangeNotify(volumeEvents) != 0) return false;
                    vol = v;
                    volId = id;
                    o = null;   // 듣는 동안 갖고 있는다
                    return true;
                }
                finally
                {
                    if (o != null) Marshal.ReleaseComObject(o);
                    if (dev != null) Marshal.ReleaseComObject(dev);
                }
            }

            void Leave()
            {
                if (vol == null) return;
                try { vol.UnregisterControlChangeNotify(volumeEvents); } catch { }   // 뽑힌 장치면 실패할 수 있다
                Marshal.ReleaseComObject(vol);
                vol = null;
                volId = null;
            }

            public void Dispose()
            {
                Leave();
                try { en.UnregisterEndpointNotificationCallback(deviceEvents); } catch { }
                Marshal.ReleaseComObject(en);
            }
        }

        // 알림 안에서 예외가 나가면 Windows 쪽으로 새어 나간다 → 모두 여기서 막는다
        static int Raise(Action a) { try { a(); } catch { } return 0; }

        sealed class VolumeEvents : IAudioEndpointVolumeCallback
        {
            readonly Action changed;
            public VolumeEvents(Action changed) { this.changed = changed; }

            // data = AUDIO_VOLUME_NOTIFICATION_DATA: 맨 앞 16바이트가 바꾼 쪽의 꼬리표(guidEventContext)
            public int OnNotify(IntPtr data)
            {
                return Raise(delegate
                {
                    if (data != IntPtr.Zero && (Guid)Marshal.PtrToStructure(data, typeof(Guid)) == OwnChange) return;
                    changed();
                });
            }
        }

        sealed class DeviceEvents : IMMNotificationClient
        {
            readonly Action changed;
            public DeviceEvents(Action changed) { this.changed = changed; }

            public int OnDeviceStateChanged(string id, int state) { return Raise(changed); }
            public int OnDeviceAdded(string id) { return Raise(changed); }
            public int OnDeviceRemoved(string id) { return Raise(changed); }
            public int OnDefaultDeviceChanged(int flow, int role, string id) { return flow == eRender ? Raise(changed) : 0; }
            public int OnPropertyValueChanged(string id, PROPERTYKEY key) { return 0; }   // 자주 오고 볼 것이 없다
        }

        // ---------- 내부 ----------

        static IMMDeviceEnumerator CreateEnumerator()
        {
            return (IMMDeviceEnumerator)Activator.CreateInstance(Type.GetTypeFromCLSID(new Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")));
        }

        // 기본 출력을 물은 결과: true = 있음, false = 정말 없음. 그 밖의 실패(막 바뀌는 순간 · 소리 서비스 멈춤)는 예외 →
        // '없음' 으로 잘못 알면 음량 '모름' 이 바로 화면에 남고 다시 시도하지도 않는다 (V_3.4, Codex · CodeRabbit #25)
        internal static bool HasDefault(int hr)
        {
            if (hr == E_NOTFOUND) return false;
            Check(hr);
            return true;
        }

        // 기본 출력의 id, 출력 장치가 하나도 없으면 null. 조회에 실패하면 예외.
        static string DefaultId(IMMDeviceEnumerator en)
        {
            IMMDevice dev;
            if (!HasDefault(en.GetDefaultAudioEndpoint(eRender, eMultimedia, out dev))) return null;
            try { string id; Check(dev.GetId(out id)); return id; }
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
            [PreserveSig] int RegisterEndpointNotificationCallback(IMMNotificationClient client);
            [PreserveSig] int UnregisterEndpointNotificationCallback(IMMNotificationClient client);
        }

        // 아래 두 개는 Windows 가 부르고 깜빡이가 구현한다 (V_3.1)
        [ComImport, Guid("7991EEC9-7E89-4D85-8390-6C703CEC60C0"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IMMNotificationClient
        {
            [PreserveSig] int OnDeviceStateChanged([MarshalAs(UnmanagedType.LPWStr)] string id, int state);
            [PreserveSig] int OnDeviceAdded([MarshalAs(UnmanagedType.LPWStr)] string id);
            [PreserveSig] int OnDeviceRemoved([MarshalAs(UnmanagedType.LPWStr)] string id);
            [PreserveSig] int OnDefaultDeviceChanged(int flow, int role, [MarshalAs(UnmanagedType.LPWStr)] string id);
            [PreserveSig] int OnPropertyValueChanged([MarshalAs(UnmanagedType.LPWStr)] string id, PROPERTYKEY key);
        }

        [ComImport, Guid("657804FA-D6AD-4496-8A60-352752AF4F89"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IAudioEndpointVolumeCallback
        {
            [PreserveSig] int OnNotify(IntPtr data);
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
            [PreserveSig] int RegisterControlChangeNotify(IAudioEndpointVolumeCallback notify);
            [PreserveSig] int UnregisterControlChangeNotify(IAudioEndpointVolumeCallback notify);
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
