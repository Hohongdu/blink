// macOS (Apple Silicon) 장치 제어 (koffi 로 macOS 시스템 함수를 직접 부른다). C# Mac V_0.1 과 같은 방법·규칙.
//   외부 모니터: IOAVService 로 DDC/CI (전원 D6 — 끄기는 대기 04 만, 밝기 10)
//               IOAVService* 는 Apple 비공개 함수지만 MonitorControl·m1ddc 같은 앱이 쓰는 방법
//   노트북 화면: DisplayServices (비공개 프레임워크)
//   소리      : CoreAudio
//   잠자기    : pmset sleepnow (Mac 은 관리자 권한 없이 바로 최대 절전에 들어가는 방법이 없어 '잠자기'로 둔다)
import * as koffi from 'koffi';
import { execFileSync } from 'node:child_process';
import { type Backend, type Monitor, clamp, pause, headName, outputSide } from './backend';
import type { OutputDevice } from '../shared/types';

type Ptr = unknown;
const FW = (name: string) => `/System/Library/Frameworks/${name}.framework/${name}`;

// ================= CoreFoundation =================

const cf = koffi.load(FW('CoreFoundation'));
const kCFStringEncodingUTF8 = 0x08000100;
const kCFNumberSInt64Type = 4;
const CFStringCreateWithCString = cf.func('void *CFStringCreateWithCString(void *alloc, str s, uint32_t encoding)');
const CFRelease = cf.func('void CFRelease(void *obj)');
const CFGetTypeID = cf.func('size_t CFGetTypeID(void *obj)');
const CFStringGetTypeID = cf.func('size_t CFStringGetTypeID()');
const CFNumberGetTypeID = cf.func('size_t CFNumberGetTypeID()');
const CFDictionaryGetTypeID = cf.func('size_t CFDictionaryGetTypeID()');
const CFDictionaryGetValue = cf.func('void *CFDictionaryGetValue(void *dict, void *key)');
const CFStringGetLength = cf.func('intptr_t CFStringGetLength(void *s)');
const CFStringGetCString = cf.func('uint8_t CFStringGetCString(void *s, void *buf, intptr_t size, uint32_t encoding)');
const CFNumberGetValue = cf.func('uint8_t CFNumberGetValue(void *n, intptr_t type, _Out_ int64_t *value)');

const TID = { str: CFStringGetTypeID(), num: CFNumberGetTypeID(), dict: CFDictionaryGetTypeID() };

// 사용 후 CFRelease 해야 하는 CFString
const cfStr = (s: string): Ptr => CFStringCreateWithCString(null, s, kCFStringEncodingUTF8);

function cfToStr(obj: Ptr): string | null {
    if (!obj || CFGetTypeID(obj) !== TID.str) return null;
    const size = Number(CFStringGetLength(obj)) * 4 + 1;
    const buf = Buffer.alloc(size);
    if (!CFStringGetCString(obj, buf, size, kCFStringEncodingUTF8)) return null;
    const end = buf.indexOf(0);
    return buf.subarray(0, end < 0 ? buf.length : end).toString('utf8');
}

function cfToNum(obj: Ptr): number | null {
    if (!obj || CFGetTypeID(obj) !== TID.num) return null;
    const v = [0];
    return CFNumberGetValue(obj, kCFNumberSInt64Type, v) ? Number(v[0]) : null;
}

function dictGet(dict: Ptr, key: string): Ptr {
    if (!dict || CFGetTypeID(dict) !== TID.dict) return null;
    const k = cfStr(key);
    try { return CFDictionaryGetValue(dict, k); } finally { CFRelease(k); }
}

// ================= IOKit =================

const io = koffi.load(FW('IOKit'));
const IORegistryCreateIterator = io.func('int32_t IORegistryCreateIterator(uint32_t mainPort, str plane, uint32_t options, _Out_ uint32_t *iterator)');
const IOIteratorNext = io.func('uint32_t IOIteratorNext(uint32_t iterator)');
const IOObjectRelease = io.func('int32_t IOObjectRelease(uint32_t obj)');
const IOObjectGetClass = io.func('int32_t IOObjectGetClass(uint32_t obj, void *className)');
const IORegistryEntryCreateCFProperty = io.func('void *IORegistryEntryCreateCFProperty(uint32_t entry, void *key, void *alloc, uint32_t options)');
const IORegistryEntryGetRegistryEntryID = io.func('int32_t IORegistryEntryGetRegistryEntryID(uint32_t entry, _Out_ uint64_t *id)');
const IOAVServiceCreateWithService = io.func('void *IOAVServiceCreateWithService(void *alloc, uint32_t service)');
const IOAVServiceReadI2C = io.func('int32_t IOAVServiceReadI2C(void *service, uint32_t chip, uint32_t offset, void *buf, uint32_t size)');
const IOAVServiceWriteI2C = io.func('int32_t IOAVServiceWriteI2C(void *service, uint32_t chip, uint32_t dataAddress, void *buf, uint32_t size)');

function className(entry: number) {
    const buf = Buffer.alloc(128);   // io_name_t
    if (IOObjectGetClass(entry, buf) !== 0) return '';
    const end = buf.indexOf(0);
    return buf.subarray(0, end < 0 ? buf.length : end).toString('utf8');
}

// 속성 하나 읽기. 돌려준 값은 CFRelease 해야 한다.
function property(entry: number, key: string): Ptr {
    const k = cfStr(key);
    try { return IORegistryEntryCreateCFProperty(entry, k, null, 0); } finally { CFRelease(k); }
}

// ================= CoreGraphics / DisplayServices =================

const cg = koffi.load(FW('CoreGraphics'));
const CGRect = koffi.struct('CGRect', { x: 'double', y: 'double', width: 'double', height: 'double' });
const CGGetActiveDisplayList = cg.func('int32_t CGGetActiveDisplayList(uint32_t max, void *displays, _Out_ uint32_t *count)');
const CGDisplayIsBuiltin = cg.func('uint32_t CGDisplayIsBuiltin(uint32_t display)');
const CGDisplayBounds = cg.func('CGRect CGDisplayBounds(uint32_t display)');
const CGDisplayModelNumber = cg.func('uint32_t CGDisplayModelNumber(uint32_t display)');
const CGDisplayVendorNumber = cg.func('uint32_t CGDisplayVendorNumber(uint32_t display)');

function activeDisplays(): number[] {
    const ids = Buffer.alloc(4 * 16), n = [0];
    if (CGGetActiveDisplayList(16, ids, n) !== 0) return [];
    return Array.from({ length: n[0] }, (_, i) => ids.readUInt32LE(i * 4));
}

const builtinDisplay = () => activeDisplays().find(d => CGDisplayIsBuiltin(d) !== 0) ?? 0;

type AnyFunc = koffi.KoffiFunc<(...args: any[]) => any>;
let ds: { get: AnyFunc; set: AnyFunc } | null = null;
try {
    const lib = koffi.load('/System/Library/PrivateFrameworks/DisplayServices.framework/DisplayServices');
    ds = {
        get: lib.func('int32_t DisplayServicesGetBrightness(uint32_t display, _Out_ float *brightness)'),
        set: lib.func('int32_t DisplayServicesSetBrightness(uint32_t display, float brightness)')
    };
} catch { ds = null; }

// ================= CoreAudio =================

const ca = koffi.load(FW('CoreAudio'));
const AudioObjectHasProperty = ca.func('uint8_t AudioObjectHasProperty(uint32_t obj, void *address)');
const AudioObjectGetPropertyDataSize = ca.func('int32_t AudioObjectGetPropertyDataSize(uint32_t obj, void *address, uint32_t qualifierSize, void *qualifier, _Out_ uint32_t *size)');
const AudioObjectGetPropertyData = ca.func('int32_t AudioObjectGetPropertyData(uint32_t obj, void *address, uint32_t qualifierSize, void *qualifier, _Inout_ uint32_t *size, void *data)');
const AudioObjectSetPropertyData = ca.func('int32_t AudioObjectSetPropertyData(uint32_t obj, void *address, uint32_t qualifierSize, void *qualifier, uint32_t size, void *data)');

// 네 글자 코드 → 숫자 ('dOut' 등)
const code = (s: string) => ((s.charCodeAt(0) << 24) | (s.charCodeAt(1) << 16) | (s.charCodeAt(2) << 8) | s.charCodeAt(3)) >>> 0;
const A = {
    system: 1,
    global: code('glob'), output: code('outp'),
    devices: code('dev#'), defaultOutput: code('dOut'), defaultSystemOutput: code('sOut'),
    name: code('lnam'), streams: code('stm#'), transport: code('tran'),
    volume: code('volm'), mute: code('mute'), builtIn: code('bltn')
};

function address(selector: number, scope: number, element = 0) {
    const b = Buffer.alloc(12);
    b.writeUInt32LE(selector, 0); b.writeUInt32LE(scope, 4); b.writeUInt32LE(element, 8);
    return b;
}

const has = (obj: number, sel: number, scope: number, el = 0) => AudioObjectHasProperty(obj, address(sel, scope, el)) !== 0;

function get(obj: number, sel: number, scope: number, el = 0): Buffer | null {
    const a = address(sel, scope, el), size = [0];
    if (AudioObjectGetPropertyDataSize(obj, a, 0, null, size) !== 0) return null;
    const data = Buffer.alloc(size[0]);
    return AudioObjectGetPropertyData(obj, a, 0, null, size, data) === 0 ? data : null;
}

const set = (obj: number, sel: number, scope: number, data: Buffer, el = 0) =>
    AudioObjectSetPropertyData(obj, address(sel, scope, el), 0, null, data.length, data) === 0;

function defaultDevice() {
    const d = get(A.system, A.defaultOutput, A.global);
    return d && d.length >= 4 ? d.readUInt32LE(0) : 0;
}

// 전체 음량이 없는 장치는 왼쪽·오른쪽 채널(1, 2)로 다룬다
function volumeElements(dev: number) {
    if (has(dev, A.volume, A.output, 0)) return [0];
    return [1, 2].filter(ch => has(dev, A.volume, A.output, ch));
}

// ================= DDC/CI =================
// 모니터 I2C 주소 0x37, 보내는 쪽 주소 0x51, 받는 쪽 0x6E

const DdcChip = 0x37, DdcData = 0x51;
const VcpPower = 0xD6, VcpBrightness = 0x10;

function checksum(data: Buffer, count: number) {
    let c = 0x6E ^ 0x51;
    for (let i = 0; i < count; i++) c ^= data[i];
    return c;
}

function ddcWrite(svc: Ptr, vcp: number, value: number) {
    const d = Buffer.from([0x84, 0x03, vcp, (value >> 8) & 0xFF, value & 0xFF, 0]);
    d[5] = checksum(d, 5);
    for (let i = 0; i < 3; i++) {
        if (IOAVServiceWriteI2C(svc, DdcChip, DdcData, d, 6) === 0) { pause(50); return true; }
        pause(100);
    }
    return false;
}

function ddcRead(svc: Ptr, vcp: number) {
    const q = Buffer.from([0x82, 0x01, vcp, 0]);
    q[3] = checksum(q, 3);
    for (let attempt = 0; attempt < 3; attempt++) {
        if (IOAVServiceWriteI2C(svc, DdcChip, DdcData, q, 4) !== 0) { pause(100); continue; }
        pause(50);   // 모니터가 답을 준비할 시간
        const r = Buffer.alloc(12);
        if (IOAVServiceReadI2C(svc, DdcChip, DdcData, r, 12) !== 0) { pause(100); continue; }
        // 답: … 0x02(VCP 답) 결과(0=성공) 코드 종류 최대H 최대L 현재H 현재L …
        for (let i = 0; i + 7 < r.length; i++)
            if (r[i] === 0x02 && r[i + 1] === 0x00 && r[i + 2] === vcp) return (r[i + 6] << 8) | r[i + 7];
        pause(100);
    }
    return -1;
}

// ================= 모니터 찾기 =================

interface AvEntry { productName: string; productId: number; vendorId: number; service: Ptr }

// 레지스트리 항목 ID → IOAVService (다시 찾을 때마다 새로 만들지 않도록)
const serviceCache = new Map<string, Ptr>();

// IOService 트리를 처음부터 끝까지 훑으면서,
// 화면 정보(DisplayAttributes)를 가진 항목 바로 뒤에 나오는 외부(External) DCPAVServiceProxy 를 그 화면의 DDC 통로로 짝짓는다.
function scanAvServices(): AvEntry[] {
    const list: AvEntry[] = [];
    const it = [0];
    if (IORegistryCreateIterator(0, 'IOService', 1 /* recursive */, it) !== 0) return list;
    let pending: AvEntry | null = null;
    try {
        let entry: number;
        while ((entry = IOIteratorNext(it[0])) !== 0) {
            try {
                const attrs = property(entry, 'DisplayAttributes');
                if (attrs) {
                    try {
                        const product = dictGet(attrs, 'ProductAttributes');
                        pending = {
                            productName: cfToStr(dictGet(product, 'ProductName')) ?? '',
                            productId: cfToNum(dictGet(product, 'ProductID')) ?? -1,
                            vendorId: cfToNum(dictGet(product, 'LegacyManufacturerID')) ?? -1,
                            service: null
                        };
                    } finally { CFRelease(attrs); }
                }

                if (className(entry) !== 'DCPAVServiceProxy') continue;
                const owner = pending;
                pending = null;

                const loc = property(entry, 'Location');
                const location = cfToStr(loc);
                if (loc) CFRelease(loc);
                if (location !== 'External') continue;   // 내장 화면 통로는 건너뜀

                const id: (number | bigint)[] = [0];
                IORegistryEntryGetRegistryEntryID(entry, id);
                const key = String(id[0]);
                let svc = serviceCache.get(key);
                if (!svc) {
                    svc = IOAVServiceCreateWithService(null, entry);
                    if (svc) serviceCache.set(key, svc);
                }
                if (!svc) continue;
                list.push({ ...(owner ?? { productName: '', productId: -1, vendorId: -1 }), service: svc });
            } finally { IOObjectRelease(entry); }
        }
    } finally { IOObjectRelease(it[0]); }
    return list;
}

// ================= Backend =================

export function createMacBackend(): Backend {
    const svc = (m: Monitor) => m.handle;

    return {
        info: {
            platform: 'mac',
            label: 'macOS 시험판',
            sleepLabel: '잠자기',
            sleepBusy: '잠자기에 들어가는 중…',
            sleepOk: '✓  잠자기 요청을 보냈어요',
            sleepFail: '잠자기에 들어가지 못했어요'
        },

        findSideMonitors() {
            const result = new Map<number, Monitor>();
            let av: AvEntry[];
            try { av = scanAvServices(); } catch { return result; }

            const displays = activeDisplays();
            const builtin = displays.find(d => CGDisplayIsBuiltin(d) !== 0) ?? 0;
            const externals = displays.filter(d => CGDisplayIsBuiltin(d) === 0)
                .map(d => ({ bounds: CGDisplayBounds(d), model: CGDisplayModelNumber(d), vendor: CGDisplayVendorNumber(d) }))
                .sort((a, b) => a.bounds.x - b.bounds.x);

            // 화면 ↔ DDC 통로 짝짓기 — 추측으로 짝짓지 않는다 (잘못 짝지으면 왼쪽 끄기가 오른쪽으로 간다, Codex 검토 2번)
            //   1) 제품 번호(+제조사 번호)가 맞는 통로가 딱 하나일 때만 짝짓기 (같은 모델 두 대처럼 애매하면 건너뜀)
            //   2) 그래도 남은 화면과 통로가 정확히 하나씩이면 그 둘을 짝짓기
            //   나머지는 짝짓지 않는다 → 화면에는 '연결 안 됨'
            const unused = [...av];
            const pairs: { centerX: number; av: AvEntry }[] = [];
            const left = [...externals];
            for (const d of externals) {
                const hits = unused.filter(a => a.productId === d.model && (a.vendorId < 0 || a.vendorId === d.vendor));
                if (hits.length !== 1) continue;
                unused.splice(unused.indexOf(hits[0]), 1);
                left.splice(left.indexOf(d), 1);
                pairs.push({ centerX: d.bounds.x + d.bounds.width / 2, av: hits[0] });
            }
            if (left.length === 1 && unused.length === 1) {
                pairs.push({ centerX: left[0].bounds.x + left[0].bounds.width / 2, av: unused[0] });
            }

            // 왼쪽·오른쪽: 노트북 화면 가운데를 기준으로. 노트북 화면이 꺼져 있으면 왼쪽부터 1, 2
            let center: number | null = null;
            if (builtin) { const b = CGDisplayBounds(builtin); center = b.x + b.width / 2; }
            pairs.sort((a, b) => a.centerX - b.centerX);
            for (let i = 0; i < pairs.length && result.size < 2; i++) {
                let side = center !== null ? (pairs[i].centerX < center ? 1 : 2) : i + 1;
                if (result.has(side)) side = side === 1 ? 2 : 1;   // 같은 쪽에 두 대면 하나를 반대쪽으로
                if (result.has(side)) continue;
                const a = pairs[i].av;
                result.set(side, { side, model: a.productName || '외부 모니터', handle: a.service });
            }
            return result;
        },

        readPower: m => svc(m) ? ddcRead(svc(m), VcpPower) : -1,
        // 끄기는 대기(04)만 쓴다. 05 는 DDC 로 다시 켤 수 없는 모델이 있다.
        setPower: (m, on) => !!svc(m) && ddcWrite(svc(m), VcpPower, on ? 1 : 4),
        readBrightness: m => svc(m) ? ddcRead(svc(m), VcpBrightness) : -1,
        setBrightness: (m, v) => !!svc(m) && ddcWrite(svc(m), VcpBrightness, clamp(v)),

        readLaptopBrightness() {
            try {
                const d = builtinDisplay(), b = [0];
                if (!ds || !d || ds.get(d, b) !== 0) return -1;
                return Math.round(b[0] * 100);
            } catch { return -1; }
        },
        setLaptopBrightness(v) {
            try {
                const d = builtinDisplay();
                return !!ds && !!d && ds.set(d, clamp(v) / 100) === 0;
            } catch { return false; }
        },

        getVolume() {
            try {
                const dev = defaultDevice(), els = volumeElements(dev);
                if (!dev || els.length === 0) return -1;
                let sum = 0;
                for (const el of els) {
                    const d = get(dev, A.volume, A.output, el);
                    if (!d) return -1;
                    sum += d.readFloatLE(0);
                }
                return Math.round(sum / els.length * 100);
            } catch { return -1; }
        },
        setVolume(v) {
            try {
                const dev = defaultDevice(), els = volumeElements(dev);
                if (!dev || els.length === 0) return false;
                const data = Buffer.alloc(4);
                data.writeFloatLE(clamp(v) / 100, 0);
                let ok = true;
                for (const el of els) ok = set(dev, A.volume, A.output, data, el) && ok;
                return ok;
            } catch { return false; }
        },
        getMute() {
            try {
                const d = get(defaultDevice(), A.mute, A.output);
                return !!d && d.length >= 4 && d.readUInt32LE(0) !== 0;
            } catch { return false; }
        },
        setMute(mute) {
            try {
                const dev = defaultDevice(), data = Buffer.alloc(4);
                data.writeUInt32LE(mute ? 1 : 0, 0);
                return !!dev && has(dev, A.mute, A.output) && set(dev, A.mute, A.output, data);
            } catch { return false; }
        },

        listOutputs(sides) {
            const list: OutputDevice[] = [];
            try {
                const all = get(A.system, A.devices, A.global);
                if (!all) return list;
                const def = defaultDevice();
                for (let i = 0; i + 4 <= all.length; i += 4) {
                    const dev = all.readUInt32LE(i);
                    const streams = get(dev, A.streams, A.output);
                    if (!streams || streams.length === 0) continue;   // 출력이 없는 장치(마이크 등)

                    let name = '';
                    const n = get(dev, A.name, A.global);
                    if (n && n.length >= 8) {
                        const ref = koffi.decode(n, 0, 'void *');
                        name = cfToStr(ref) ?? '';
                        if (ref) CFRelease(ref);
                    }
                    const t = get(dev, A.transport, A.global);
                    const builtIn = !!t && t.length >= 4 && t.readUInt32LE(0) === A.builtIn;
                    const side = outputSide(name, sides);
                    list.push({ id: String(dev), name: headName(name), driver: '', isDefault: dev === def, isBuiltIn: builtIn && side === 0, side });
                }
            } catch { /* 읽은 데까지 */ }
            return list;
        },

        // 기본 출력과 알림음 출력을 함께 바꾼다 (Windows 판이 두 역할을 함께 바꾸는 것과 같음)
        setDefaultOutput(id) {
            try {
                const data = Buffer.alloc(4);
                data.writeUInt32LE(Number(id), 0);
                const ok = set(A.system, A.defaultOutput, A.global, data);
                set(A.system, A.defaultSystemOutput, A.global, data);
                return ok;
            } catch { return false; }
        },

        sleep() {
            try { execFileSync('/usr/bin/pmset', ['sleepnow'], { timeout: 5000 }); return true; }
            catch { return false; }
        }
    };
}
