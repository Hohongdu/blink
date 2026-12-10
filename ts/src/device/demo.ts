// 가짜 장치: --demo 로 실행하면 화면 흐름만 미리 본다. 실제 장치는 건드리지 않는다.
import { type Backend, type Monitor, pause } from './backend';

export function createDemoBackend(): Backend {
    const power = new Map([[1, 1], [2, 4]]);
    const bright = new Map([[1, 58], [2, 30]]);
    let laptop = 60, volume = 30, muted = false, defaultOut = 'left';
    const isMac = process.platform === 'darwin';
    const label = isMac ? '잠자기' : '최대 절전 모드';
    const wait = () => pause(120);   // 실제 장치처럼 약간 늦게 답한다

    return {
        info: {
            platform: 'demo',
            label: '화면 미리보기 · 가짜 장치',
            sleepLabel: label,
            sleepBusy: label + (isMac ? '에' : '로') + ' 들어가는 중…',
            sleepOk: '',
            sleepFail: label + (isMac ? '에' : '로') + ' 들어가지 못했어요 (미리보기라 실행 안 함)'
        },
        findSideMonitors: () => new Map<number, Monitor>([
            [1, { side: 1, model: 'ZEUSLAP-HDMI', handle: null }],
            [2, { side: 2, model: 'HG560T34', handle: null }]
        ]),
        readPower: m => { wait(); return power.get(m.side) ?? -1; },
        setPower: (m, on) => { wait(); power.set(m.side, on ? 1 : 4); return true; },
        readBrightness: m => { wait(); return bright.get(m.side) ?? -1; },
        setBrightness: (m, v) => { wait(); bright.set(m.side, v); return true; },
        readLaptopBrightness: () => laptop,
        setLaptopBrightness: v => { laptop = v; return true; },
        getVolume: () => volume,
        setVolume: v => { volume = v; return true; },
        getMute: () => muted,
        setMute: m => { muted = m; return true; },
        listOutputs: () => [
            { id: 'left', name: 'ZEUSLAP-HDMI', driver: 'NVIDIA High Definition Audio', side: 1, isBuiltIn: false, isDefault: defaultOut === 'left' },
            { id: 'laptop', name: isMac ? 'MacBook Pro 스피커' : 'Speakers', driver: 'Realtek(R) Audio', side: 0, isBuiltIn: true, isDefault: defaultOut === 'laptop' },
            { id: 'right', name: 'HG560T34', driver: 'NVIDIA High Definition Audio', side: 2, isBuiltIn: false, isDefault: defaultOut === 'right' },
            // 출력 장치 4개 이상 화면 시험용: 환경 변수 BLINK_DEMO_HEADPHONES=1 일 때만
            ...(process.env.BLINK_DEMO_HEADPHONES ? [{ id: 'phones', name: 'Headphones', driver: 'Bluetooth', side: 0, isBuiltIn: false, isDefault: defaultOut === 'phones' }] : [])
        ],
        setDefaultOutput: id => { defaultOut = id; return true; },
        sleep: () => false   // 미리보기에서는 실행하지 않는다
    };
}
