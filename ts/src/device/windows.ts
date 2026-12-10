// Windows 장치 제어 (koffi 로 Windows 시스템 함수를 직접 부른다). C# 판 V_1.3 과 같은 방법·규칙.
//   사이드 모니터: user32 로 화면 위치 → dxva2 DDC/CI (전원 D6 — 끄기는 대기 04 만, 밝기 10)
//   모니터 이름  : 레지스트리의 EDID (C# 판이 쓰던 WmiMonitorID 와 같은 값)
//   노트북 밝기  : WMI root\wmi WmiMonitorBrightness / WmiSetBrightness
//   소리        : Core Audio (IMMDeviceEnumerator, IAudioEndpointVolume), 기본 출력은 IPolicyConfig
//   최대 절전    : powrprof SetSuspendState
import * as koffi from 'koffi';
import { type Backend, type Monitor, clamp, pause, headName, driverName, outputSide } from './backend';
import type { OutputDevice } from '../shared/types';

// ================= 시스템 함수 선언 =================

const user32 = koffi.load('user32.dll');
const dxva2 = koffi.load('dxva2.dll');
const advapi32 = koffi.load('advapi32.dll');
const ole32 = koffi.load('ole32.dll');
const oleaut32 = koffi.load('oleaut32.dll');
const powrprof = koffi.load('powrprof.dll');

const RECT = koffi.struct('RECT', { left: 'int32_t', top: 'int32_t', right: 'int32_t', bottom: 'int32_t' });
const MONITORINFOEXW = koffi.struct('MONITORINFOEXW', {
    cbSize: 'uint32_t', rcMonitor: RECT, rcWork: RECT, dwFlags: 'uint32_t',
    szDevice: koffi.array('char16_t', 32, 'String')
});
const DISPLAY_DEVICEW = koffi.struct('DISPLAY_DEVICEW', {
    cb: 'uint32_t',
    DeviceName: koffi.array('char16_t', 32, 'String'),
    DeviceString: koffi.array('char16_t', 128, 'String'),
    StateFlags: 'uint32_t',
    DeviceID: koffi.array('char16_t', 128, 'String'),
    DeviceKey: koffi.array('char16_t', 128, 'String')
});
koffi.proto('int __stdcall MonitorEnumProc(void *hMonitor, void *hdc, void *rect, intptr_t data)');

const EnumDisplayMonitors = user32.func('int __stdcall EnumDisplayMonitors(void *hdc, void *clip, MonitorEnumProc *proc, intptr_t data)');
const GetMonitorInfoW = user32.func('int __stdcall GetMonitorInfoW(void *hMonitor, _Inout_ MONITORINFOEXW *info)');
const EnumDisplayDevicesW = user32.func('int __stdcall EnumDisplayDevicesW(str16 device, uint32_t index, _Inout_ DISPLAY_DEVICEW *dd, uint32_t flags)');

const GetNumberOfPhysicalMonitorsFromHMONITOR = dxva2.func('int __stdcall GetNumberOfPhysicalMonitorsFromHMONITOR(void *hMonitor, _Out_ uint32_t *count)');
const GetPhysicalMonitorsFromHMONITOR = dxva2.func('int __stdcall GetPhysicalMonitorsFromHMONITOR(void *hMonitor, uint32_t count, void *monitors)');
const DestroyPhysicalMonitors = dxva2.func('int __stdcall DestroyPhysicalMonitors(uint32_t count, void *monitors)');
const GetVCPFeatureAndVCPFeatureReply = dxva2.func('int __stdcall GetVCPFeatureAndVCPFeatureReply(void *h, uint8_t code, void *type, _Out_ uint32_t *current, _Out_ uint32_t *maximum)');
const SetVCPFeature = dxva2.func('int __stdcall SetVCPFeature(void *h, uint8_t code, uint32_t value)');

const RegGetValueW = advapi32.func('int32_t __stdcall RegGetValueW(intptr_t hkey, str16 subKey, str16 value, uint32_t flags, void *type, void *data, _Inout_ uint32_t *size)');

const CoInitializeEx = ole32.func('int32_t __stdcall CoInitializeEx(void *reserved, uint32_t coinit)');
const CoInitializeSecurity = ole32.func('int32_t __stdcall CoInitializeSecurity(void *sd, int32_t authSvcCount, void *authSvc, void *reserved1, uint32_t authnLevel, uint32_t impLevel, void *authList, uint32_t caps, void *reserved3)');
const CoCreateInstance = ole32.func('int32_t __stdcall CoCreateInstance(void *clsid, void *outer, uint32_t ctx, void *iid, _Out_ void **obj)');
const CoSetProxyBlanket = ole32.func('int32_t __stdcall CoSetProxyBlanket(void *proxy, uint32_t authn, uint32_t authz, void *principal, uint32_t authnLevel, uint32_t impLevel, void *authInfo, uint32_t caps)');
const CoTaskMemFree = ole32.func('void __stdcall CoTaskMemFree(void *p)');
const PropVariantClear = ole32.func('int32_t __stdcall PropVariantClear(void *pv)');
const SysAllocString = oleaut32.func('void * __stdcall SysAllocString(str16 s)');
const SysFreeString = oleaut32.func('void __stdcall SysFreeString(void *s)');
const VariantClear = oleaut32.func('int32_t __stdcall VariantClear(void *v)');

const SetSuspendState = powrprof.func('uint8_t __stdcall SetSuspendState(uint8_t hibernate, uint8_t force, uint8_t wakeupEventsDisabled)');

// ================= COM 도우미 =================
// COM 객체 = 함수 표(vtable)를 가리키는 포인터. n 번째 함수를 꺼내 부른다 (0~2 는 IUnknown).

const P = {
    release: koffi.proto('uint32_t __stdcall ComRelease(void *self)'),
    // IMMDeviceEnumerator
    enumEndpoints: koffi.proto('int32_t __stdcall EnumAudioEndpoints(void *self, int32_t flow, uint32_t mask, _Out_ void **col)'),
    defaultEndpoint: koffi.proto('int32_t __stdcall GetDefaultAudioEndpoint(void *self, int32_t flow, int32_t role, _Out_ void **dev)'),
    // IMMDeviceCollection
    colCount: koffi.proto('int32_t __stdcall CollectionGetCount(void *self, _Out_ uint32_t *count)'),
    colItem: koffi.proto('int32_t __stdcall CollectionItem(void *self, uint32_t i, _Out_ void **dev)'),
    // IMMDevice
    activate: koffi.proto('int32_t __stdcall DeviceActivate(void *self, void *iid, uint32_t ctx, void *params, _Out_ void **iface)'),
    openStore: koffi.proto('int32_t __stdcall DeviceOpenPropertyStore(void *self, uint32_t access, _Out_ void **store)'),
    getId: koffi.proto('int32_t __stdcall DeviceGetId(void *self, _Out_ void **id)'),
    // IPropertyStore
    storeGet: koffi.proto('int32_t __stdcall StoreGetValue(void *self, void *key, void *value)'),
    // IAudioEndpointVolume
    setScalar: koffi.proto('int32_t __stdcall SetMasterVolumeLevelScalar(void *self, float level, void *ctx)'),
    getScalar: koffi.proto('int32_t __stdcall GetMasterVolumeLevelScalar(void *self, _Out_ float *level)'),
    setMute: koffi.proto('int32_t __stdcall EndpointSetMute(void *self, int32_t mute, void *ctx)'),
    getMute: koffi.proto('int32_t __stdcall EndpointGetMute(void *self, _Out_ int32_t *mute)'),
    // IPolicyConfig
    setDefault: koffi.proto('int32_t __stdcall SetDefaultEndpoint(void *self, str16 id, int32_t role)'),
    // WMI
    connect: koffi.proto('int32_t __stdcall WbemConnectServer(void *self, void *ns, void *user, void *pw, void *locale, int32_t flags, void *authority, void *ctx, _Out_ void **svc)'),
    getObject: koffi.proto('int32_t __stdcall WbemGetObject(void *self, void *path, int32_t flags, void *ctx, _Out_ void **obj, void *result)'),
    execQuery: koffi.proto('int32_t __stdcall WbemExecQuery(void *self, void *lang, void *query, int32_t flags, void *ctx, _Out_ void **en)'),
    execMethod: koffi.proto('int32_t __stdcall WbemExecMethod(void *self, void *path, void *method, int32_t flags, void *ctx, void *inParams, _Out_ void **outParams, void *result)'),
    enumNext: koffi.proto('int32_t __stdcall WbemEnumNext(void *self, int32_t timeout, uint32_t count, _Out_ void **obj, _Out_ uint32_t *returned)'),
    objGet: koffi.proto('int32_t __stdcall WbemObjGet(void *self, str16 name, int32_t flags, void *value, void *type, void *flavor)'),
    objPut: koffi.proto('int32_t __stdcall WbemObjPut(void *self, str16 name, int32_t flags, void *value, int32_t type)'),
    spawn: koffi.proto('int32_t __stdcall WbemSpawnInstance(void *self, int32_t flags, _Out_ void **inst)'),
    getMethod: koffi.proto('int32_t __stdcall WbemGetMethod(void *self, str16 name, int32_t flags, _Out_ void **inSig, _Out_ void **outSig)')
};

type Ptr = unknown;

function vcall(obj: Ptr, index: number, proto: koffi.TypeObject, ...args: unknown[]): any {
    const vtbl = koffi.decode(obj, 'void *');
    const fn = koffi.decode(vtbl, index * 8, 'void *');
    return koffi.call(fn, proto, obj, ...args);
}

function release(obj: Ptr) { if (obj) vcall(obj, 2, P.release); }

function guid(s: string) {
    const h = s.replace(/[{}-]/g, '');
    const b = Buffer.alloc(16);
    b.writeUInt32LE(parseInt(h.slice(0, 8), 16), 0);
    b.writeUInt16LE(parseInt(h.slice(8, 12), 16), 4);
    b.writeUInt16LE(parseInt(h.slice(12, 16), 16), 6);
    for (let i = 0; i < 8; i++) b[8 + i] = parseInt(h.slice(16 + i * 2, 18 + i * 2), 16);
    return b;
}

function create(clsid: Buffer, iid: Buffer, ctx = 23 /* CLSCTX_ALL */): Ptr | null {
    const out: Ptr[] = [null];
    return CoCreateInstance(clsid, null, ctx, iid, out) === 0 ? out[0] : null;
}

const CLSID_MMDeviceEnumerator = guid('BCDE0395-E52F-467C-8E3D-C4579291692E');
const IID_IMMDeviceEnumerator = guid('A95664D2-9614-4F35-A746-DE8DB63617E6');
const IID_IAudioEndpointVolume = guid('5CDF2C82-841E-4546-9722-0CF74078229A');
const CLSID_PolicyConfigClient = guid('870af99c-171d-4f9e-af0d-e63df40c2bc9');
const IID_IPolicyConfig = guid('f8679f50-850a-41cf-9c72-430f290290c8');
const CLSID_WbemLocator = guid('4590f811-1d3a-11d0-891f-00aa004b2e24');
const IID_IWbemLocator = guid('dc12a687-737f-11cf-884d-00aa004b2e24');

// PKEY_Device_FriendlyName = {a45c254e-df1c-4efd-8020-67d146a850e0}, 14
const PKEY_FriendlyName = Buffer.concat([guid('a45c254e-df1c-4efd-8020-67d146a850e0'), Buffer.from([14, 0, 0, 0])]);

const eRender = 0, eConsole = 0, eMultimedia = 1, DEVICE_STATE_ACTIVE = 1;

// ================= 모니터 =================

interface WinHandle { hMonitor: Ptr; device: string; centerX: number }

const VcpPower = 0xD6, VcpBrightness = 0x10;
const PowerOn = 1;
// 04 = 대기(DPM off). 05(완전 끄기)는 DDC 응답까지 꺼져 전원 버튼을 눌러야 할 수 있어 쓰지 않는다.
const PowerStandby = 4;
const PHYSICAL_MONITOR_SIZE = 8 + 128 * 2;

function withPhysicalHandle(m: Monitor, action: (h: Ptr) => boolean): boolean {
    const hMon = (m.handle as WinHandle).hMonitor;
    const count = [0];
    if (!GetNumberOfPhysicalMonitorsFromHMONITOR(hMon, count) || count[0] === 0) return false;
    const arr = Buffer.alloc(PHYSICAL_MONITOR_SIZE * count[0]);
    if (!GetPhysicalMonitorsFromHMONITOR(hMon, count[0], arr)) return false;
    try { return action(koffi.decode(arr, 0, 'void *')); }
    finally { DestroyPhysicalMonitors(count[0], arr); }
}

function readVcp(m: Monitor, code: number): number {
    let value = -1;
    withPhysicalHandle(m, h => {
        const cur = [0], max = [0];
        if (!GetVCPFeatureAndVCPFeatureReply(h, code, null, cur, max)) return false;
        value = cur[0];
        return true;
    });
    return value;
}

function setVcp(m: Monitor, code: number, value: number, tries = 3, gap = 300): boolean {
    for (let i = 0; i < tries; i++) {
        if (withPhysicalHandle(m, h => !!SetVCPFeature(h, code, value))) return true;
        pause(gap);
    }
    return false;
}

// \\.\DISPLAYn → EDID 모델명 (예: ZEUSLAP-HDMI). 레지스트리 Enum\DISPLAY\<모델>\<인스턴스>\Device Parameters\EDID
const HKEY_LOCAL_MACHINE = -2147483646;   // (HKEY)0x80000002 를 부호 있는 정수로
const RRF_RT_REG_BINARY = 0x08;

function lookupModel(device: string): string | null {
    try {
        const dd = { cb: koffi.sizeof(DISPLAY_DEVICEW), DeviceName: '', DeviceString: '', StateFlags: 0, DeviceID: '', DeviceKey: '' };
        if (!EnumDisplayDevicesW(device, 0, dd, 1 /* EDD_GET_DEVICE_INTERFACE_NAME */)) return null;
        // 예: \\?\DISPLAY#APT1600#5&23cd59&0&UID4352#{guid}
        const parts = dd.DeviceID.split('#');
        if (parts.length < 3) return null;
        const key = `SYSTEM\\CurrentControlSet\\Enum\\DISPLAY\\${parts[1]}\\${parts[2]}\\Device Parameters`;
        const buf = Buffer.alloc(1024), size = [buf.length];
        if (RegGetValueW(HKEY_LOCAL_MACHINE, key, 'EDID', RRF_RT_REG_BINARY, null, buf, size) !== 0) return null;
        // 18바이트 설명 칸 4개(54, 72, 90, 108) 중 종류 0xFC = 모니터 이름
        for (let at = 54; at + 18 <= Math.min(size[0], 126); at += 18) {
            if (buf[at] === 0 && buf[at + 1] === 0 && buf[at + 2] === 0 && buf[at + 3] === 0xFC) {
                const name = buf.subarray(at + 5, at + 18).toString('latin1').split('\n')[0].trim();
                return name || null;
            }
        }
    } catch { /* 이름을 못 읽으면 장치 이름으로 */ }
    return null;
}

// ================= 노트북 밝기 (WMI) =================

const VT_I4 = 3, VT_BSTR = 8, VT_UI1 = 17;
const WBEM_FLAG_FORWARD_ONLY = 0x20, WBEM_FLAG_RETURN_IMMEDIATELY = 0x10, WBEM_INFINITE = -1;

let wbem: Ptr | null = null;
let brightnessCall: { inSig: Ptr; path: string } | null = null;

function blanket(proxy: Ptr) {
    // RPC_C_AUTHN_WINNT, RPC_C_AUTHZ_NONE, RPC_C_AUTHN_LEVEL_CALL, RPC_C_IMP_LEVEL_IMPERSONATE, EOAC_NONE
    CoSetProxyBlanket(proxy, 10, 0, null, 3, 3, null, 0);
}

function bstr<T>(texts: string[], use: (b: Ptr[]) => T): T {
    const b = texts.map(t => SysAllocString(t));
    try { return use(b); } finally { b.forEach(x => SysFreeString(x)); }
}

function services(): Ptr | null {
    if (wbem) return wbem;
    const loc = create(CLSID_WbemLocator, IID_IWbemLocator, 1 /* CLSCTX_INPROC_SERVER */);
    if (!loc) return null;
    try {
        const svc: Ptr[] = [null];
        const hr = bstr(['ROOT\\WMI'], ([ns]) => vcall(loc, 3, P.connect, ns, null, null, null, 0, null, null, svc));
        if (hr !== 0 || !svc[0]) return null;
        blanket(svc[0]);
        wbem = svc[0];
        return wbem;
    } finally { release(loc); }
}

// WQL 질의 결과를 하나씩 넘긴다. each 가 true 를 돌려주면 멈춘다.
function wmiQuery(wql: string, each: (obj: Ptr) => boolean) {
    const svc = services();
    if (!svc) return;
    const en: Ptr[] = [null];
    const hr = bstr(['WQL', wql], ([lang, q]) => vcall(svc, 20, P.execQuery, lang, q, WBEM_FLAG_FORWARD_ONLY | WBEM_FLAG_RETURN_IMMEDIATELY, null, en));
    if (hr !== 0 || !en[0]) return;
    blanket(en[0]);
    try {
        for (;;) {
            const obj: Ptr[] = [null], got = [0];
            vcall(en[0], 4, P.enumNext, WBEM_INFINITE, 1, obj, got);
            if (got[0] === 0 || !obj[0]) break;
            let stop = false;
            try { stop = each(obj[0]); } finally { release(obj[0]); }
            if (stop) break;
        }
    } finally { release(en[0]); }
}

// 속성 하나 읽기 (숫자 또는 글자)
function wmiGet(obj: Ptr, name: string): number | string | null {
    const v = Buffer.alloc(24);   // VARIANT
    if (vcall(obj, 4, P.objGet, name, 0, v, null, null) !== 0) return null;
    try {
        switch (v.readUInt16LE(0)) {
            case VT_UI1: return v.readUInt8(8);
            case VT_I4: return v.readInt32LE(8);
            case VT_BSTR: { const p = koffi.decode(v, 8, 'void *'); return p ? koffi.decode.string16(p) : ''; }
            default: return null;
        }
    } finally { VariantClear(v); }
}

function wmiPut(obj: Ptr, name: string, vt: number, value: number) {
    const v = Buffer.alloc(24);
    v.writeUInt16LE(vt, 0);
    if (vt === VT_UI1) v.writeUInt8(value, 8); else v.writeInt32LE(value, 8);
    return vcall(obj, 5, P.objPut, name, 0, v, 0) === 0;
}

// WmiSetBrightness 를 부를 준비: 인자 모양(inSig)과 대상 경로는 한 번만 찾아 둔다
function prepareBrightnessCall() {
    if (brightnessCall) return brightnessCall;
    const svc = services();
    if (!svc) return null;
    const cls: Ptr[] = [null];
    if (bstr(['WmiMonitorBrightnessMethods'], ([name]) => vcall(svc, 6, P.getObject, name, 0, null, cls, null)) !== 0 || !cls[0]) return null;
    try {
        const inSig: Ptr[] = [null], outSig: Ptr[] = [null];
        if (vcall(cls[0], 19, P.getMethod, 'WmiSetBrightness', 0, inSig, outSig) !== 0 || !inSig[0]) return null;
        release(outSig[0]);
        let path = '';
        wmiQuery('SELECT __PATH FROM WmiMonitorBrightnessMethods', o => { path = String(wmiGet(o, '__PATH') ?? ''); return true; });
        if (!path) { release(inSig[0]); return null; }
        brightnessCall = { inSig: inSig[0], path };
        return brightnessCall;
    } finally { release(cls[0]); }
}

// ================= 소리 =================

function withEnumerator<T>(fallback: T, use: (en: Ptr) => T): T {
    const en = create(CLSID_MMDeviceEnumerator, IID_IMMDeviceEnumerator);
    if (!en) return fallback;
    try { return use(en); } catch { return fallback; } finally { release(en); }
}

function deviceId(dev: Ptr): string {
    const out: Ptr[] = [null];
    if (vcall(dev, 5, P.getId, out) !== 0 || !out[0]) return '';
    try { return koffi.decode.string16(out[0]); } finally { CoTaskMemFree(out[0]); }
}

function friendlyName(dev: Ptr): string | null {
    const store: Ptr[] = [null];
    if (vcall(dev, 4, P.openStore, 0 /* STGM_READ */, store) !== 0 || !store[0]) return null;
    try {
        const pv = Buffer.alloc(24);   // PROPVARIANT
        if (vcall(store[0], 5, P.storeGet, PKEY_FriendlyName, pv) !== 0) return null;
        try {
            if (pv.readUInt16LE(0) !== 31 /* VT_LPWSTR */) return null;
            const p = koffi.decode(pv, 8, 'void *');
            return p ? koffi.decode.string16(p) : null;
        } finally { PropVariantClear(pv); }
    } finally { release(store[0]); }
}

function withDefaultVolume<T>(fallback: T, use: (vol: Ptr) => T): T {
    return withEnumerator(fallback, en => {
        const dev: Ptr[] = [null];
        if (vcall(en, 4, P.defaultEndpoint, eRender, eMultimedia, dev) !== 0 || !dev[0]) return fallback;
        try {
            const vol: Ptr[] = [null];
            if (vcall(dev[0], 3, P.activate, IID_IAudioEndpointVolume, 23, null, vol) !== 0 || !vol[0]) return fallback;
            try { return use(vol[0]); } finally { release(vol[0]); }
        } finally { release(dev[0]); }
    });
}

// ================= Backend =================

export function createWindowsBackend(): Backend {
    CoInitializeEx(null, 0 /* COINIT_MULTITHREADED */);
    // 이미 다른 곳에서 정했으면 실패하지만 상관없다 (WMI 는 CoSetProxyBlanket 으로 따로 맞춘다)
    CoInitializeSecurity(null, -1, null, null, 0, 3, null, 0, null);

    return {
        info: {
            platform: 'win',
            label: 'Windows',
            sleepLabel: '최대 절전 모드',
            sleepBusy: '최대 절전 모드로 들어가는 중…',
            sleepOk: '✓  최대 절전 모드에서 돌아왔어요',
            sleepFail: '최대 절전 모드로 들어가지 못했어요. Windows 전원 설정을 확인해 주세요.'
        },

        // 주 모니터를 기준으로, 가운데 x좌표가 더 왼쪽이면 왼쪽 모니터, 오른쪽이면 오른쪽 모니터.
        // 한쪽에 여러 대가 있으면 주 모니터에 가장 가까운 것을 고른다.
        findSideMonitors() {
            const result = new Map<number, Monitor>();
            const others: WinHandle[] = [];
            let primaryCenter: number | null = null;

            EnumDisplayMonitors(null, null, (hMonitor: Ptr) => {
                const info = {
                    cbSize: koffi.sizeof(MONITORINFOEXW),
                    rcMonitor: { left: 0, top: 0, right: 0, bottom: 0 }, rcWork: { left: 0, top: 0, right: 0, bottom: 0 },
                    dwFlags: 0, szDevice: ''
                };
                if (!GetMonitorInfoW(hMonitor, info)) return 1;
                const r = info.rcMonitor;
                const centerX = r.left + Math.trunc((r.right - r.left) / 2);
                if (info.dwFlags & 1 /* MONITORINFOF_PRIMARY */) primaryCenter = centerX;
                else others.push({ hMonitor, device: info.szDevice, centerX });
                return 1;
            }, 0);

            if (primaryCenter === null) return result;
            const pc: number = primaryCenter;
            let left: WinHandle | null = null, right: WinHandle | null = null;
            for (const m of others) {
                if (m.centerX < pc) { if (!left || m.centerX > left.centerX) left = m; }
                else { if (!right || m.centerX < right.centerX) right = m; }
            }
            for (const [side, h] of [[1, left], [2, right]] as const) {
                if (!h) continue;
                result.set(side, { side, model: lookupModel(h.device) ?? h.device.replace('\\\\.\\', ''), handle: h });
            }
            return result;
        },

        readPower: m => readVcp(m, VcpPower),
        // 막 깨어난 모니터는 신호를 다시 잡는 동안 DDC 에 답하지 않으므로 몇 번 다시 시도한다
        setPower: (m, on) => setVcp(m, VcpPower, on ? PowerOn : PowerStandby, on ? 3 : 2, 1000),

        readBrightness(m) {
            for (let i = 0; i < 3; i++) {
                const v = readVcp(m, VcpBrightness);
                if (v >= 0) return v;
                pause(200);
            }
            return -1;
        },
        setBrightness: (m, v) => setVcp(m, VcpBrightness, clamp(v)),

        readLaptopBrightness() {
            let value = -1;
            try {
                wmiQuery('SELECT CurrentBrightness FROM WmiMonitorBrightness', o => {
                    const v = wmiGet(o, 'CurrentBrightness');
                    if (typeof v === 'number') value = v;
                    return true;
                });
            } catch { /* 노트북 화면이 없거나 꺼져 있음 */ }
            return value;
        },

        setLaptopBrightness(v) {
            try {
                const call = prepareBrightnessCall();
                const svc = services();
                if (!call || !svc) return false;
                const inst: Ptr[] = [null];
                if (vcall(call.inSig, 15, P.spawn, 0, inst) !== 0 || !inst[0]) return false;
                try {
                    if (!wmiPut(inst[0], 'Timeout', VT_I4, 1) || !wmiPut(inst[0], 'Brightness', VT_UI1, clamp(v))) return false;
                    // 호출 자체의 결과(HRESULT)와, 메서드가 돌려준 ReturnValue(있으면)를 모두 본다 (Codex 검토 5번)
                    const out: Ptr[] = [null];
                    const hr = bstr([call.path, 'WmiSetBrightness'], ([path, method]) =>
                        vcall(svc, 24, P.execMethod, path, method, 0, null, inst[0], out, null));
                    let rv: number | string | null = null;
                    if (out[0]) { try { rv = wmiGet(out[0], 'ReturnValue'); } finally { release(out[0]); } }
                    return hr === 0 && (rv === null || rv === 0);
                } finally { release(inst[0]); }
            } catch { return false; }
        },

        getVolume: () => withDefaultVolume(-1, vol => {
            const level = [0];
            return vcall(vol, 9, P.getScalar, level) === 0 ? Math.round(level[0] * 100) : -1;
        }),
        setVolume: v => withDefaultVolume(false, vol => vcall(vol, 7, P.setScalar, clamp(v) / 100, null) === 0),
        getMute: () => withDefaultVolume(false, vol => {
            const m = [0];
            return vcall(vol, 15, P.getMute, m) === 0 && m[0] !== 0;
        }),
        setMute: mute => withDefaultVolume(false, vol => vcall(vol, 14, P.setMute, mute ? 1 : 0, null) === 0),

        listOutputs(sides) {
            return withEnumerator<OutputDevice[]>([], en => {
                const list: OutputDevice[] = [];
                let defId = '';
                const def: Ptr[] = [null];
                if (vcall(en, 4, P.defaultEndpoint, eRender, eMultimedia, def) === 0 && def[0]) {
                    try { defId = deviceId(def[0]); } finally { release(def[0]); }
                }
                const col: Ptr[] = [null];
                if (vcall(en, 3, P.enumEndpoints, eRender, DEVICE_STATE_ACTIVE, col) !== 0 || !col[0]) return list;
                try {
                    const count = [0];
                    vcall(col[0], 3, P.colCount, count);
                    for (let i = 0; i < count[0]; i++) {
                        const dev: Ptr[] = [null];
                        if (vcall(col[0], 4, P.colItem, i, dev) !== 0 || !dev[0]) continue;
                        try {
                            const id = deviceId(dev[0]);
                            const full = friendlyName(dev[0]) ?? id;
                            const head = headName(full);
                            const side = outputSide(full, sides);
                            const builtIn = side === 0 && (/^speaker/i.test(head) || head.startsWith('스피커'));
                            list.push({ id, name: head, driver: driverName(full), isDefault: id === defId, isBuiltIn: builtIn, side });
                        } finally { release(dev[0]); }
                    }
                } finally { release(col[0]); }
                return list;
            });
        },

        // Windows 설정의 "출력 장치 선택"과 같은 일. 공식 문서에 없는 IPolicyConfig 를 쓰지만 Windows 7~11 에서 같은 방식으로 동작한다.
        // 일반(eConsole)·멀티미디어 두 역할을 함께 바꾼다.
        setDefaultOutput(id) {
            const policy = create(CLSID_PolicyConfigClient, IID_IPolicyConfig);
            if (!policy) return false;
            try {
                const a = vcall(policy, 13, P.setDefault, id, eConsole) === 0;
                const b = vcall(policy, 13, P.setDefault, id, eMultimedia) === 0;
                return a && b;
            } catch { return false; } finally { release(policy); }
        },

        // 확인 없이 바로 최대 절전. 깨어나면 돌아온다.
        sleep: () => SetSuspendState(1, 0, 1) !== 0   // 세 번째 1 = 깨우기 타이머로 저절로 켜지지 않게 (TS V_0.5)
    };
}
