// 깜빡이 TypeScript 판 — 시작점 (Electron main 프로세스)
//   창 하나를 띄우고, 화면에서 온 장치 명령을 장치 담당 스레드(worker.js)로 넘긴다.
//   실행: 깜빡이.exe  (가짜 장치로 화면만 보기: 깜빡이.exe --demo)
import { app, BrowserWindow, ipcMain, Menu, nativeTheme, shell } from 'electron';
import { Worker } from 'node:worker_threads';
import * as path from 'node:path';
import type { DeviceMethod } from './shared/types';

const demo = process.argv.includes('--demo');

if (!app.requestSingleInstanceLock()) {
    app.quit();   // 이미 열려 있으면 그 창을 앞으로 (아래 second-instance)
} else {
    start();
}

function start() {
    app.setAppUserModelId('local.blink.kkambbagi.ts');
    nativeTheme.themeSource = 'dark';   // Windows 제목 표시줄도 어둡게

    // ---- 장치 담당 스레드 ----
    // 스레드가 끝나면(오류·종료) 기다리던 요청에 모두 실패로 답하고, 다음 요청 때 새로 띄운다.
    // 예전에는 끝난 스레드에 요청을 보내 답이 영영 오지 않아 화면이 '확인 중…'에 멈출 수 있었다 (Codex 검토 7번).
    let worker: Worker | null = null;
    let quitting = false;
    const starts: number[] = [];   // 최근 1분 안에 띄운 시각 — 계속 죽으면 더 띄우지 않는다
    let seq = 0;
    const waiting = new Map<number, { resolve: (v: unknown) => void; reject: (e: Error) => void }>();

    const failAll = (e: Error) => {
        for (const w of waiting.values()) w.reject(e);
        waiting.clear();
    };

    function startWorker(): Worker | null {
        const now = Date.now();
        while (starts.length && now - starts[0] > 60_000) starts.shift();
        if (starts.length >= 3) return null;   // 1분 안에 세 번 넘게 죽으면 포기 (같은 오류 반복)
        starts.push(now);

        const w = new Worker(path.join(__dirname, 'worker.js'), { workerData: { demo } });
        w.on('message', (r: { id: number; ok: boolean; value?: unknown; error?: string }) => {
            const p = waiting.get(r.id);
            if (!p) return;
            waiting.delete(r.id);
            if (r.ok) p.resolve(r.value); else p.reject(new Error(r.error));
        });
        w.on('error', (e: unknown) => failAll(e instanceof Error ? e : new Error(String(e))));
        w.on('exit', code => {
            if (worker === w) worker = null;
            if (!quitting) failAll(new Error('장치 담당 스레드가 멈췄어요 (종료 코드 ' + code + ')'));
        });
        return w;
    }

    ipcMain.handle('dev', (_e, method: DeviceMethod, args: unknown[]) =>
        new Promise((resolve, reject) => {
            worker ??= startWorker();
            if (!worker) { reject(new Error('장치 담당 스레드를 시작하지 못했어요. 앱을 다시 켜 주세요.')); return; }
            const id = ++seq;
            waiting.set(id, { resolve, reject });
            worker.postMessage({ id, method, args });
        }));
    ipcMain.handle('app-version', () => app.getVersion());
    ipcMain.on('beep', () => shell.beep());

    // ---- 창 ----
    let win: BrowserWindow | null = null;

    app.on('second-instance', () => {
        if (!win) return;
        if (win.isMinimized()) win.restore();
        win.focus();
    });

    app.whenReady().then(() => {
        if (process.platform === 'darwin') {
            // Mac: 앱 메뉴(종료)와 편집 메뉴(숫자 칸 복사·붙여넣기)만
            Menu.setApplicationMenu(Menu.buildFromTemplate([{ role: 'appMenu' }, { role: 'editMenu' }, { role: 'windowMenu' }]));
        } else {
            Menu.setApplicationMenu(null);
        }

        win = new BrowserWindow({
            useContentSize: true, width: 470, height: 376,
            resizable: false, maximizable: false, fullscreenable: false,
            show: false, backgroundColor: '#14161b',
            icon: process.platform === 'win32' ? path.join(__dirname, 'app.ico') : undefined,
            webPreferences: {
                preload: path.join(__dirname, 'preload.js'),
                contextIsolation: true, sandbox: true, nodeIntegration: false
            }
        });
        win.loadFile(path.join(__dirname, 'ui', 'index.html'));
        win.once('ready-to-show', () => win?.show());
        win.on('closed', () => { win = null; });
    });

    app.on('window-all-closed', () => {
        quitting = true;
        void worker?.terminate();
        app.quit();
    });
}
