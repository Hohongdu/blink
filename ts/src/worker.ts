// 장치 담당 스레드. 화면에서 온 명령을 하나씩 차례로 실행한다 (DDC 명령이 겹치지 않도록).
// 장치 명령은 수백 ms 씩 걸릴 수 있어서, 창을 다루는 main 스레드와 떼어 둔다.
import { parentPort, workerData } from 'node:worker_threads';
import type { Backend, Monitor } from './device/backend';
import { pause } from './device/backend';
import type { DeviceCalls, Snapshot } from './shared/types';

function createBackend(): Backend {
    if (workerData?.demo) return require('./device/demo').createDemoBackend();
    if (process.platform === 'win32') return require('./device/windows').createWindowsBackend();
    if (process.platform === 'darwin') return require('./device/mac').createMacBackend();
    return require('./device/demo').createDemoBackend();
}

const dev = createBackend();
let sides = new Map<number, Monitor>();   // 마지막으로 찾은 사이드 모니터

function monitor(side: number) {
    if (!sides.has(side)) sides = dev.findSideMonitors();
    return sides.get(side);
}

// 전원 상태 읽기: 한 번 답이 없으면 두 번 더 (상태가 바뀌는 중인 모니터는 잠깐 DDC 에 답하지 않는다)
function readPower(m: Monitor) {
    for (let i = 0; i < 3; i++) {
        const p = dev.readPower(m);
        if (p >= 0) return p;
        pause(200);
    }
    return -1;
}

const inState = (p: number, on: boolean) => on ? p === 1 : p > 1;

// 전원 명령 뒤: 모니터가 새 상태를 알려 줄 때까지 기다린다 (켜기 최대 8초, 끄기 최대 4초)
// 이것 없이 바로 읽으면 '응답 없음'(-1)이 화면에 남아, 꺼진 모니터에 끄기를 막지 못했다 (2026-12-09 시험)
function settlePower(m: Monitor, on: boolean) {
    const end = Date.now() + (on ? 8000 : 4000);
    let p = -1;
    while (Date.now() < end) {
        pause(500);
        p = dev.readPower(m);
        if (inState(p, on)) break;
    }
    return p;
}

const calls: DeviceCalls = {
    info: () => dev.info,

    snapshot(): Snapshot {
        sides = dev.findSideMonitors();
        const snap: Snapshot = { sides: [], powers: {}, brights: {}, volume: -1, muted: false, outputs: [] };
        for (const [side, m] of sides) {
            snap.sides.push({ side, model: m.model });
            snap.powers[side] = readPower(m);
            snap.brights[side] = dev.readBrightness(m);
        }
        const laptop = dev.readLaptopBrightness();
        if (laptop >= 0) snap.brights[3] = laptop;
        snap.volume = dev.getVolume();
        snap.muted = dev.getMute();
        snap.outputs = dev.listOutputs(sides);
        return snap;
    },

    // 실행 직전에 모니터를 다시 찾고 전원 상태를 다시 읽는다: 이미 그 상태면 실행하지 않는다
    power(side, on) {
        sides = dev.findSideMonitors();
        const m = sides.get(side);
        if (!m) return { found: false, already: false, ok: false, power: -1 };
        const p = readPower(m);
        if (inState(p, on)) return { found: true, already: true, ok: false, power: p };
        const ok = dev.setPower(m, on);
        return { found: true, already: false, ok, power: ok ? settlePower(m, on) : readPower(m) };
    },

    readBright(key) {
        if (key === 3) return dev.readLaptopBrightness();
        const m = monitor(key);
        return m ? dev.readBrightness(m) : -1;
    },
    setBright(key, value) {
        if (key === 3) return dev.setLaptopBrightness(value);
        const m = monitor(key);
        return !!m && dev.setBrightness(m, value);
    },

    getVolume: () => dev.getVolume(),
    setVolume(value) {
        const ok = dev.setVolume(value);
        dev.setMute(false);   // 음량을 고르면 음소거도 푼다
        return ok;
    },
    setMute: mute => dev.setMute(mute),
    listOutputs: () => dev.listOutputs(sides),
    setOutput: id => dev.setDefaultOutput(id),

    sleep() {
        pause(300);   // 안내 글자가 그려질 시간
        return dev.sleep();
    }
};

parentPort!.on('message', (msg: { id: number; method: keyof DeviceCalls; args: unknown[] }) => {
    let reply: { id: number; ok: boolean; value?: unknown; error?: string };
    try {
        const fn = calls[msg.method] as (...a: unknown[]) => unknown;
        reply = { id: msg.id, ok: true, value: fn(...msg.args) };
    } catch (e) {
        reply = { id: msg.id, ok: false, error: e instanceof Error ? e.message : String(e) };
    }
    parentPort!.postMessage(reply);
});
