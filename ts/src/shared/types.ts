// 화면(renderer)과 장치 쪽(worker)이 함께 쓰는 자료 모양.
// 값 규칙은 C# 판과 같다: 전원 1 = 켜짐, 2~5 = 대기·꺼짐, -1 = 못 읽음 / 밝기·음량 0~100, -1 = 못 읽음

export interface SideInfo {
    side: number;      // 1 왼쪽, 2 오른쪽
    model: string;     // 예: ZEUSLAP-HDMI
}

export interface OutputDevice {
    id: string;
    name: string;        // 운영체제가 알려 준 장치 이름 (괄호 앞부분)
    driver: string;      // 괄호 안 드라이버 이름 (Windows), 없으면 ""
    isDefault: boolean;
    isBuiltIn: boolean;  // 노트북 내장 스피커
    side: number;        // 모니터 스피커면 1/2, 아니면 0
}

export interface Snapshot {
    sides: SideInfo[];
    powers: Record<number, number>;
    brights: Record<number, number>;   // 1 왼쪽, 2 오른쪽, 3 노트북
    volume: number;
    muted: boolean;
    outputs: OutputDevice[];
}

export interface BackendInfo {
    platform: 'win' | 'mac' | 'demo';
    label: string;        // 창 제목 뒤에 붙는 설명
    sleepLabel: string;   // 첫 화면 버튼 ("최대 절전 모드" / "잠자기")
    sleepBusy: string;    // 버튼을 누른 직후 안내
    sleepOk: string;
    sleepFail: string;
}

export interface PowerResult {
    found: boolean;
    already: boolean;   // 실행 직전 다시 읽어 보니 이미 그 상태
    ok: boolean;
    power: number;      // 명령 뒤 모니터가 자리 잡은 전원 상태 (-1 = 못 읽음)
}

// worker 가 받는 명령과 돌려주는 값
export interface DeviceCalls {
    info(): BackendInfo;
    snapshot(): Snapshot;
    power(side: number, on: boolean): PowerResult;
    readBright(key: number): number;
    setBright(key: number, value: number): boolean;
    getVolume(): number;
    setVolume(value: number): boolean;   // 음량을 바꾸면 음소거도 푼다
    setMute(mute: boolean): boolean;
    listOutputs(): OutputDevice[];
    setOutput(id: string): boolean;
    sleep(): boolean;
}

export type DeviceMethod = keyof DeviceCalls;

// preload 가 화면에 열어 주는 창구
export interface DeviceBridge {
    call<M extends DeviceMethod>(method: M, ...args: Parameters<DeviceCalls[M]>): Promise<ReturnType<DeviceCalls[M]>>;
    appVersion(): Promise<string>;   // package.json 의 version (예: 0.1.0)
    beep(): void;                     // 운영체제 경고음 (전원 거부 때)
}
