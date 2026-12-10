// 운영체제별 장치 제어 약속. C# 판의 IDeviceBackend 와 같은 일을 한다.
// 이 파일 아래(device/*)는 모두 worker 스레드에서만 돈다 (장치 명령이 화면을 멈추지 않도록).
import type { BackendInfo, OutputDevice } from '../shared/types';

export interface Monitor {
    side: number;
    model: string;
    handle: unknown;   // 운영체제별 제어 핸들 (Windows HMONITOR / Mac IOAVService)
}

export interface Backend {
    info: BackendInfo;
    findSideMonitors(): Map<number, Monitor>;
    readPower(m: Monitor): number;
    setPower(m: Monitor, on: boolean): boolean;
    readBrightness(m: Monitor): number;
    setBrightness(m: Monitor, value: number): boolean;

    readLaptopBrightness(): number;
    setLaptopBrightness(value: number): boolean;

    getVolume(): number;
    setVolume(value: number): boolean;
    getMute(): boolean;
    setMute(mute: boolean): boolean;
    listOutputs(sides: Map<number, Monitor>): OutputDevice[];
    setDefaultOutput(id: string): boolean;

    sleep(): boolean;
}

export const clamp = (v: number, lo = 0, hi = 100) => Math.max(lo, Math.min(hi, Math.round(v)));

// 작업 사이 쉬는 시간 (worker 스레드라 화면은 멈추지 않는다)
const sleepCell = new Int32Array(new SharedArrayBuffer(4));
export function pause(ms: number) { Atomics.wait(sleepCell, 0, 0, ms); }

// "ZEUSLAP-HDMI(NVIDIA High Definition Audio)" → "ZEUSLAP-HDMI"
export function headName(name: string) {
    const p = name.indexOf('(');
    return (p > 0 ? name.slice(0, p) : name).trim();
}

// "ZEUSLAP-HDMI(NVIDIA High Definition Audio)" → "NVIDIA High Definition Audio"
export function driverName(name: string) {
    const a = name.indexOf('('), b = name.lastIndexOf(')');
    return a >= 0 && b > a ? name.slice(a + 1, b) : '';
}

// 출력 장치가 어느 모니터의 스피커인지: 장치 이름과 모니터 모델명이 서로 포함되면 그 모니터 (0 = 모니터 아님)
export function outputSide(name: string, sides: Map<number, Monitor>) {
    const head = headName(name).toLowerCase();
    if (!head) return 0;
    for (const [side, m] of sides) {
        const model = m.model.toLowerCase();
        if (model && (head.includes(model) || model.includes(head))) return side;
    }
    return 0;
}
