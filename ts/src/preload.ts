// 화면(웹 페이지)에 열어 주는 창구는 이것뿐: 장치 명령 보내기, 버전 읽기.
// 화면 쪽은 Node·파일·시스템에 직접 손대지 못한다 (contextIsolation + sandbox).
import { contextBridge, ipcRenderer } from 'electron';
import type { DeviceBridge } from './shared/types';

const bridge: DeviceBridge = {
    call: (method, ...args) => ipcRenderer.invoke('dev', method, args),
    appVersion: () => ipcRenderer.invoke('app-version'),
    beep: () => ipcRenderer.send('beep')
};

contextBridge.exposeInMainWorld('device', bridge);
