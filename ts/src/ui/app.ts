// 깜빡이 화면 (TypeScript). C# 판 V_1.3 / Mac V_0.1 과 같은 흐름·배치·규칙
//   1단계: 1 전원 / 2 밝기 / 3 소리  (+ 오른쪽 아래 최대 절전 모드·잠자기 버튼)
//   전원: 켜기·끄기 → 왼쪽·오른쪽 모니터 (이미 그 상태면 거부)
//   밝기: 왼쪽 모니터 · 노트북 · 오른쪽 모니터 → 낮게·보통·밝게 (0 = 고급)
//   소리: 음량 (작게·보통·크게, 0 = 고급, M = 음소거) / 출력 장치
// 장치 명령은 모두 window.device.call(...) 로 보내고, 실제 실행은 장치 담당 스레드가 한다.
import type { BackendInfo, DeviceBridge, OutputDevice, SideInfo } from '../shared/types';

declare global { interface Window { device: DeviceBridge } }
const device = window.device;

// ================= 색 · 규칙 · 이름 =================

const Palette = {
    Surface: 'rgb(32, 35, 43)', SurfaceHover: 'rgb(40, 44, 54)', SurfacePressed: 'rgb(27, 30, 37)', SurfaceDisabled: 'rgb(25, 27, 33)',
    Border: 'rgb(52, 57, 68)',
    Text: 'rgb(240, 242, 246)', TextDim: 'rgb(172, 178, 190)', TextFaint: 'rgb(118, 124, 136)',
    On: 'rgb(82, 204, 145)', Off: 'rgb(244, 112, 112)', Idle: 'rgb(128, 134, 146)', Warn: 'rgb(240, 184, 86)',
    Power: 'rgb(122, 162, 247)', Light: 'rgb(246, 210, 120)', Sound: 'rgb(182, 152, 248)'
};
const stateColor = (p: number) => p === 1 ? Palette.On : p < 0 ? Palette.Warn : Palette.Idle;

const PowerRule = {
    // 이미 원하는 전원 상태인가: 켜기 → 1, 끄기 → 2~5. 못 읽었으면(-1) false (막지 않음)
    alreadyInState: (power: number, on: boolean) => on ? power === 1 : power > 1,
    text: (p: number) => p === 1 ? '켜짐' : p >= 2 && p <= 4 ? '꺼짐(대기)' : p === 5 ? '꺼짐' : '응답 없음'
};

// 화면에 보이는 장치 이름은 모두 여기서 만든다 (V_1.1 이름 통일 규칙)
const Names = {
    Laptop: '노트북',
    sideName: (side: number) => side === 1 ? '왼쪽' : '오른쪽',
    monitor: (side: number) => Names.sideName(side) + ' 모니터',
    // 밝기 대상 번호: 1 왼쪽, 2 오른쪽, 3 노트북
    target: (key: number) => key === 3 ? Names.Laptop : Names.monitor(key),
    output(d: OutputDevice) {
        if (d.side > 0) return Names.monitor(d.side);
        if (d.isBuiltIn) return Names.Laptop;
        if (/headphone/i.test(d.name) || d.name.includes('헤드폰')) return '헤드폰';
        return d.name;
    },
    // 받침에 맞춰 "로/으로": 노트북으로, 왼쪽 모니터로
    ro(word: string) {
        if (!word) return '(으)로';
        const c = word.charCodeAt(word.length - 1);
        if (c < 0xAC00 || c > 0xD7A3) return '(으)로';
        const jong = (c - 0xAC00) % 28;
        return jong === 0 || jong === 8 ? '로' : '으로';
    }
};

const $ = <T extends HTMLElement = HTMLElement>(id: string) => document.getElementById(id) as T;
const text = (el: HTMLElement) => el.querySelector('span') as HTMLSpanElement;
const show = (el: HTMLElement, visible: boolean) => el.classList.toggle('hidden', !visible);
const wait = (ms: number) => new Promise(r => setTimeout(r, ms));

// ================= 선택 카드 =================

class Card {
    readonly el = document.createElement('div');
    private readonly num = document.createElement('div');
    private readonly cap = document.createElement('div');
    private readonly capText = document.createElement('span');
    private readonly status = document.createElement('div');
    private readonly dot = document.createElement('i');
    private readonly statusText = document.createElement('span');
    private readonly detail = document.createElement('div');

    private number = '';
    private accent = Palette.TextDim;
    private statusColor = Palette.TextDim;
    private hover = false;
    private pressed = false;
    private busy = false;
    private blocked = false;
    private enabled = true;
    private flashTimer = 0;
    onClick: () => void = () => {};

    constructor(parent: HTMLElement) {
        this.el.className = 'card';
        this.num.className = 'num';
        this.cap.className = 'cap';
        this.status.className = 'status';
        this.dot.className = 'dot';
        this.detail.className = 'detail';
        this.cap.append(this.capText);
        this.status.append(this.dot, this.statusText);
        this.el.append(this.num, this.cap, this.status, this.detail);
        parent.append(this.el);

        this.el.addEventListener('mouseenter', () => { this.hover = true; this.update(); });
        this.el.addEventListener('mouseleave', () => { this.hover = false; this.pressed = false; this.update(); });
        this.el.addEventListener('mousedown', e => {
            if (e.button === 0 && (this.enabled || this.blocked)) { this.pressed = true; this.update(); }
        });
        this.el.addEventListener('mouseup', () => {
            const fire = this.pressed && this.hover;
            this.pressed = false;
            this.update();
            if (fire) this.onClick();
        });
        this.el.addEventListener('animationend', () => this.el.classList.remove('shake'));
        this.update();
    }

    get cardEnabled() { return this.enabled; }
    get isBusy() { return this.busy; }
    get isBlocked() { return this.blocked; }
    get visible() { return !this.el.classList.contains('hidden'); }

    set(number: string, caption: string, status: string, statusColor: string, statusDot: boolean, detail: string, accent: string, enabled: boolean) {
        this.number = number;
        this.capText.textContent = caption;
        this.statusText.textContent = status;
        this.statusColor = statusColor;
        this.dot.style.display = statusDot && status ? '' : 'none';
        this.detail.textContent = detail;
        this.accent = accent;
        this.enabled = enabled;
        this.update();
    }

    setBusy(v: boolean) { this.busy = v; this.update(); }
    disable() { this.enabled = false; this.update(); }
    // 이미 그 상태라 실행할 수 없는 카드: 누르면 거부 반응만
    setBlocked(v: boolean) { if (this.blocked !== v) { this.blocked = v; this.update(); } }

    shake() {
        this.el.classList.remove('shake');
        void this.el.offsetWidth;   // 애니메이션을 처음부터 다시
        this.el.classList.add('shake');
    }

    flash() {
        this.pressed = true;
        this.update();
        clearTimeout(this.flashTimer);
        this.flashTimer = window.setTimeout(() => { this.pressed = false; this.update(); }, 140);
    }

    place(x: number, w: number, visible: boolean) {
        show(this.el, visible);
        this.el.style.left = x + 'px';
        this.el.style.width = w + 'px';
        this.fitCaption();
    }

    private update() {
        const live = this.enabled || this.busy;
        const dim = this.blocked && !this.busy;
        const active = this.busy || ((this.enabled || this.blocked) && (this.hover || this.pressed));
        const s = this.el.style;
        s.background = !live ? Palette.SurfaceDisabled : this.pressed ? Palette.SurfacePressed : (this.hover || this.busy) ? Palette.SurfaceHover : Palette.Surface;
        s.borderColor = active ? (dim ? Palette.Warn : this.accent) : Palette.Border;
        s.borderWidth = active ? '2px' : '1.2px';
        s.cursor = this.busy ? 'wait' : dim ? 'not-allowed' : this.enabled ? 'pointer' : 'default';
        this.num.textContent = this.busy ? '···' : this.number;
        this.num.style.color = live && !dim ? this.accent : Palette.TextFaint;
        this.capText.style.color = live ? Palette.Text : Palette.TextFaint;
        this.statusText.style.color = live ? this.statusColor : Palette.TextFaint;
        this.dot.style.background = live ? this.statusColor : Palette.TextFaint;
        this.detail.style.color = live ? Palette.TextDim : Palette.TextFaint;
        this.fitCaption();
    }

    // 긴 제목(장치 이름)은 카드 너비에 맞게 줄인다
    private fitCaption() {
        this.capText.style.transform = '';
        const room = this.cap.clientWidth, need = this.capText.scrollWidth;
        if (room > 0 && need > room) this.capText.style.transform = `scale(${room / need})`;
    }
}

// ================= 아래 상태 줄 =================

class Chip {
    private readonly dot = document.createElement('i');
    private readonly title = document.createElement('b');
    private readonly state = document.createElement('span');
    constructor(private readonly el: HTMLElement) {
        this.dot.className = 'dot';
        el.append(this.dot, this.title, this.state);
    }
    set(title: string, state: string, color: string) {
        this.title.textContent = title;
        this.state.textContent = state;
        this.dot.style.background = color;
        this.state.style.color = color === Palette.Idle || color === Palette.TextFaint ? Palette.TextDim : color;
    }
}

// ================= 상태 =================

interface LevelTarget {
    title: string;
    kind: string;
    accent: string;
    presets: number[];
    presetNames: string[];
    read: () => Promise<number>;
    write: (v: number) => Promise<boolean>;
    current: () => number;
    store: (v: number) => void;
    // 이 대상에 쓸 값 / 이미 쓴 값. 대상마다 따로 둔다 (V_0.3: 예전에는 모든 대상이 함께 써서,
    // 쓰는 중에 대상을 바꾸면 새 값이 이전 모니터에 들어갔다 — Codex 검토 1번)
    pending: number;
    written: number;
}

enum Screen { Mode, PowerAction, PowerSide, BrightTarget, BrightLevel, SoundKind, VolumeLevel, Output, Advanced }

const BrightPresets = [20, 50, 80], BrightNames = ['낮게', '보통', '밝게'];
const VolumePresets = [10, 30, 60], VolumeNames = ['작게', '보통', '크게'];
const BrightOrder = [1, 3, 2];   // 카드 순서: 왼쪽 · 노트북 · 오른쪽

let info: BackendInfo;
let screen = Screen.Mode, advancedFrom = Screen.BrightLevel;
let turnOn = false, busy = false, refreshing = false, loaded = false;

let sides = new Map<number, SideInfo>();
let powers = new Map<number, number>();
let brights = new Map<number, number>();   // 1 왼쪽, 2 오른쪽, 3 노트북
let volume = -1;
let muted = false;
let outputs: OutputDevice[] = [];

let level: LevelTarget | null = null;
let shownLevel = 0, stepSize = 10;
let writing = false;
let messageTimer = 0;

// ================= 화면 요소 =================

const lblBack = $('back'), lblStep = $('step'), lblQuestion = $('question'), lblMessage = $('message');
const lblMute = $('mute'), lblAdvanced = $('advLink'), advanced = $('advanced');
const btnSleep = $<HTMLButtonElement>('btnSleep');
const bars = Array.from(document.querySelectorAll<HTMLElement>('.bar'));
const cards = [0, 1, 2].map(() => new Card($('cards')));
const chipLeft = new Chip($('chipLeft')), chipRight = new Chip($('chipRight'));
const slider = $<HTMLInputElement>('slider');
const sliderTitle = $('sliderTitle'), sliderValue = $('sliderValue');
const txtValue = $<HTMLInputElement>('txtValue'), txtStep = $<HTMLInputElement>('txtStep');

cards.forEach((c, i) => { c.onClick = () => choose(i + 1, false); });
lblBack.addEventListener('click', goBack);
lblMute.addEventListener('click', toggleMute);
lblAdvanced.addEventListener('click', () => { if (screen === Screen.Output) nextOutputPage(); else openAdvanced(); });
btnSleep.addEventListener('click', doSleep);
slider.addEventListener('input', () => setLevel(Number(slider.value)));
// 막대 위에서 휠: 한 칸에 1씩 (C# 판 고급 설정과 같음)
$('sliderPanel').addEventListener('wheel', e => { e.preventDefault(); setLevel(Math.max(0, shownLevel) + (e.deltaY < 0 ? 1 : -1)); }, { passive: false });
txtValue.addEventListener('keydown', e => { if (e.key === 'Enter') { e.preventDefault(); applyTypedValue(); } });
$('btnApply').addEventListener('click', applyTypedValue);
$('btnMinus').addEventListener('click', () => nudge(-1));
$('btnPlus').addEventListener('click', () => nudge(+1));
txtStep.value = String(stepSize);
txtStep.addEventListener('keydown', e => { if (e.key === 'Enter') { e.preventDefault(); applyStep(); slider.focus(); } });
txtStep.addEventListener('blur', applyStep);
// 버튼을 눌러도 포커스는 그대로 (숫자 키가 계속 먹도록)
document.querySelectorAll('button').forEach(b => b.addEventListener('mousedown', e => e.preventDefault()));
window.addEventListener('keydown', onKey, true);
window.addEventListener('focus', refreshAll);   // 창으로 돌아올 때마다 상태를 다시 읽는다

chipLeft.set(Names.monitor(1), '확인 중…', Palette.TextFaint);
chipRight.set(Names.monitor(2), '확인 중…', Palette.TextFaint);

// ================= 키보드 =================

const typingInBox = () => document.activeElement instanceof HTMLInputElement && document.activeElement.type !== 'range';

function onKey(e: KeyboardEvent) {
    if (e.key === 'Escape') { goBack(); e.preventDefault(); return; }
    if (typingInBox()) return;   // 숫자 입력 중에는 글자로

    const k = e.code;
    if (screen === Screen.Advanced) {
        if (['Digit1', 'Numpad1', 'ArrowLeft', 'ArrowDown'].includes(k)) { nudge(-1); e.preventDefault(); }
        else if (['Digit2', 'Numpad2', 'ArrowRight', 'ArrowUp'].includes(k)) { nudge(+1); e.preventDefault(); }
        else if (k === 'Backspace') { goBack(); e.preventDefault(); }
        return;
    }
    const digit = /^(Digit|Numpad)([0-3])$/.exec(k);
    if (digit) {
        const n = Number(digit[2]);
        if (n === 0) { if (isLevelScreen()) openAdvanced(); else if (screen === Screen.Output) nextOutputPage(); }
        else choose(n, true);
        e.preventDefault();
    } else if (k === 'KeyM') {
        if (screen === Screen.VolumeLevel) toggleMute();
        e.preventDefault();
    } else if (k === 'Backspace') {
        goBack();
        e.preventDefault();
    }
}

const isLevelScreen = () => screen === Screen.BrightLevel || screen === Screen.VolumeLevel;

function goBack() {
    if (busy) return;
    switch (screen) {
        case Screen.PowerAction: case Screen.BrightTarget: case Screen.SoundKind: showScreen(Screen.Mode); break;
        case Screen.PowerSide: showScreen(Screen.PowerAction); break;
        case Screen.BrightLevel: showScreen(Screen.BrightTarget); break;
        case Screen.VolumeLevel: case Screen.Output: showScreen(Screen.SoundKind); break;
        case Screen.Advanced: showScreen(advancedFrom); break;
    }
}

// ================= 화면 전환 =================

function showScreen(s: Screen) {
    screen = s;
    if (s !== Screen.Advanced) (document.activeElement as HTMLElement | null)?.blur();
    render();
    showHint();
}

function hint() {
    switch (screen) {
        case Screen.Mode: return '숫자 키 1 · 2 · 3 으로도 고를 수 있어요';
        case Screen.PowerAction: case Screen.PowerSide: case Screen.SoundKind: return '숫자 키 1 · 2 로 선택  ·  Esc 로 뒤로';
        case Screen.Output: if (outputPages() > 1) return '1 · 2 · 3 선택  ·  0 다른 장치  ·  Esc 뒤로';
            return '숫자 키 1 · 2 · 3 으로 선택  ·  Esc 로 뒤로';
        case Screen.BrightTarget: return '숫자 키 1 · 2 · 3 으로 선택  ·  Esc 로 뒤로';
        case Screen.BrightLevel: return '1 · 2 · 3 단계   ·   0 고급';
        case Screen.VolumeLevel: return '1 · 2 · 3 단계  ·  0 고급';
        case Screen.Advanced: return '1 · ← 내리기   2 · → 올리기   ·   막대를 끌어도 돼요   ·   Esc 뒤로';
    }
}

function showHint() {
    if (messageTimer) return;
    text(lblMessage).textContent = hint();
    lblMessage.style.color = Palette.TextDim;
}

function showMessage(msg: string, color: string, autoClear: boolean) {
    text(lblMessage).textContent = msg;
    lblMessage.style.color = color;
    clearTimeout(messageTimer);
    messageTimer = 0;
    if (autoClear) messageTimer = window.setTimeout(() => { messageTimer = 0; if (!busy) showHint(); }, 5000);
}

function moveMessage(x: number, w: number, align: 'left' | 'center') {
    lblMessage.style.left = x + 'px';
    lblMessage.style.width = w + 'px';
    lblMessage.className = `box ${align}`;
}

function arrangeCards(n: number) {
    const w = n > 0 ? (430 - 12 * (n - 1)) / n : 0;
    cards.forEach((c, i) => c.place(20 + i * (w + 12), w, i < n));
}

function stepIndex() {
    switch (screen) {
        case Screen.Mode: return 0;
        case Screen.PowerAction: case Screen.BrightTarget: case Screen.SoundKind: return 1;
        default: return 2;
    }
}

function flowColor() {
    switch (screen) {
        case Screen.Mode: return Palette.Text;
        case Screen.PowerAction: return Palette.Power;
        case Screen.PowerSide: return turnOn ? Palette.On : Palette.Off;
        case Screen.BrightTarget: case Screen.BrightLevel: return Palette.Light;
        case Screen.Advanced: return level ? level.accent : Palette.Text;
        default: return Palette.Sound;
    }
}

function render() {
    const adv = screen === Screen.Advanced;
    show(advanced, adv);
    show(lblBack, screen !== Screen.Mode && !busy);
    const morePages = screen === Screen.Output && outputPages() > 1;
    show(lblAdvanced, isLevelScreen() || morePages);
    text(lblAdvanced).textContent = morePages ? '다른 장치  ›' : '고급 설정  ›';
    show(lblMute, screen === Screen.VolumeLevel);
    text(lblMute).textContent = muted ? '음소거 끄기 (M)' : '음소거 (M)';
    show(btnSleep, screen === Screen.Mode);
    btnSleep.disabled = busy;
    if (screen !== Screen.PowerAction && screen !== Screen.PowerSide) cards.forEach(c => c.setBlocked(false));

    const links = isLevelScreen() || screen === Screen.Mode || morePages;
    if (!links) moveMessage(20, 430, 'center');
    else moveMessage(20, screen === Screen.VolumeLevel ? 166 : screen === Screen.Mode ? 290 : 310, 'left');

    bars.forEach((b, i) => { b.style.background = i <= stepIndex() ? flowColor() : Palette.Border; });

    switch (screen) {
        case Screen.Mode: renderMode(); break;
        case Screen.PowerAction: renderPowerAction(); break;
        case Screen.PowerSide: renderPowerSide(); break;
        case Screen.BrightTarget: renderBrightTarget(); break;
        case Screen.SoundKind: renderSoundKind(); break;
        case Screen.Output: renderOutput(); break;
        case Screen.BrightLevel: case Screen.VolumeLevel: renderLevel(); break;
        case Screen.Advanced: renderAdvanced(); break;
    }
}

function renderMode() {
    text(lblStep).textContent = '1 / 3   기능';
    text(lblQuestion).textContent = '무엇을 할까요?';
    arrangeCards(3);
    let power = '확인 중…';
    if (loaded) {
        const vals = [...powers.values()];
        const on = vals.filter(p => p === 1).length, off = vals.filter(p => p > 1).length;
        power = sides.size === 0 ? '모니터 없음' : `켜짐 ${on} · 꺼짐 ${off}`;
    }
    const sound = !loaded ? '확인 중…' : volume < 0 ? '응답 없음' : muted ? '음소거' : '음량 ' + volume;
    cards[0].set('1', '전원', '켜기 · 끄기', Palette.TextDim, false, power, Palette.Power, !busy);
    cards[1].set('2', '밝기', '3단계 · 고급', Palette.TextDim, false, '화면 ' + (sides.size + (brights.has(3) ? 1 : 0)) + '개', Palette.Light, !busy);
    cards[2].set('3', '소리', sound, Palette.TextDim, false, loaded ? '출력: ' + defaultOutputShort() : '', Palette.Sound, !busy);
}

function renderPowerAction() {
    text(lblStep).textContent = '2 / 3   전원';
    text(lblQuestion).textContent = '켤까요, 끌까요?';
    arrangeCards(2);
    cards[0].set('1', '켜기', powerSummary(false), Palette.TextDim, false, powerSummarySides(false), Palette.On, !busy);
    cards[1].set('2', '끄기', powerSummary(true), Palette.TextDim, false, powerSummarySides(true), Palette.Off, !busy);
    cards[0].setBlocked(nothingToDo(true));
    cards[1].setBlocked(nothingToDo(false));
}

function renderPowerSide() {
    text(lblStep).textContent = '3 / 3   모니터';
    text(lblQuestion).textContent = turnOn ? '어느 모니터를 켤까요?' : '어느 모니터를 끌까요?';
    arrangeCards(2);
    const accent = turnOn ? Palette.On : Palette.Off;
    for (let side = 1; side <= 2; side++) {
        const card = cards[side - 1];
        if (card.isBusy) continue;
        const m = sides.get(side);
        if (!m) {
            card.set(String(side), Names.monitor(side), loaded ? '연결 안 됨' : '확인 중…', Palette.TextFaint, false, '', accent, false);
            card.setBlocked(false);
            continue;
        }
        const p = powers.get(side);
        if (p === undefined) {
            card.set(String(side), Names.monitor(side), '확인 중…', Palette.TextDim, false, m.model, accent, !busy);
            card.setBlocked(false);
            continue;
        }
        let state = PowerRule.text(p);
        if (p === 1 && turnOn) state = '이미 켜져 있음';
        else if (p > 1 && !turnOn) state = '이미 꺼져 있음';
        card.set(String(side), Names.monitor(side), state, stateColor(p), true, m.model, accent, !busy);
        card.setBlocked(PowerRule.alreadyInState(p, turnOn));
    }
}

function renderBrightTarget() {
    text(lblStep).textContent = '2 / 3   화면';
    text(lblQuestion).textContent = '어느 화면 밝기를 바꿀까요?';
    arrangeCards(3);
    BrightOrder.forEach((key, i) => {
        const num = String(i + 1);
        const caption = Names.target(key);
        const detail = key === 3 ? '내장 화면' : sides.get(key)?.model ?? '';
        const b = brights.get(key);
        const present = key === 3 ? b !== undefined : sides.has(key);
        if (!loaded) cards[i].set(num, caption, '확인 중…', Palette.TextDim, false, detail, Palette.Light, false);
        else if (!present) cards[i].set(num, caption, '연결 안 됨', Palette.TextFaint, false, detail, Palette.Light, false);
        else if (b === undefined || b < 0) cards[i].set(num, caption, '응답 없음', Palette.Warn, false, detail, Palette.Light, false);
        else cards[i].set(num, caption, '밝기 ' + b, Palette.Text, false, detail, Palette.Light, !busy);
    });
}

function renderSoundKind() {
    text(lblStep).textContent = '2 / 3   소리';
    text(lblQuestion).textContent = '무엇을 바꿀까요?';
    arrangeCards(2);
    const vol = volume < 0 ? '응답 없음' : muted ? '음소거 · ' + volume : '지금 ' + volume;
    cards[0].set('1', '음량', vol, Palette.TextDim, false, defaultOutputShort(), Palette.Sound, !busy && volume >= 0);
    cards[1].set('2', '출력 장치', defaultOutputShort(), Palette.TextDim, false, '장치 ' + outputs.length + '개', Palette.Sound, !busy && outputs.length > 0);
}

// 보조 줄: 모니터는 모델명(전원·밝기 화면과 같은 글자), 노트북은 "내장 스피커", 그 밖은 드라이버 이름
function outputDetail(d: OutputDevice) {
    if (d.side > 0) return sides.get(d.side)?.model ?? '';
    if (d.isBuiltIn) return '내장 스피커';
    return d.driver;
}

// 출력 장치가 3개보다 많으면 3개씩 나눠 보여 준다 (0 키 / '다른 장치 ›'). 예전에는 네 번째부터 고를 수 없었다 (Codex 검토 4번)
let outputPage = 0;
const outputPages = () => Math.max(1, Math.ceil(outputs.length / 3));
const pageOutputs = () => { if (outputPage >= outputPages()) outputPage = 0; return outputs.slice(outputPage * 3, outputPage * 3 + 3); };
function nextOutputPage() {
    if (busy || outputPages() < 2) return;
    outputPage = (outputPage + 1) % outputPages();
    render();
    showHint();
}

function renderOutput() {
    const pages = outputPages(), shown = pageOutputs();
    text(lblStep).textContent = '3 / 3   출력 장치' + (pages > 1 ? `  ${outputPage + 1}/${pages}` : '');
    text(lblQuestion).textContent = '어디로 소리를 낼까요?';
    const n = Math.max(1, shown.length);
    arrangeCards(n);
    for (let i = 0; i < n; i++) {
        if (cards[i].isBusy) continue;
        const d = shown[i];
        if (!d) { cards[i].set(String(i + 1), '장치 없음', '', Palette.TextFaint, false, '', Palette.Sound, false); continue; }
        cards[i].set(String(i + 1), Names.output(d), d.isDefault ? '사용 중' : '', Palette.On, d.isDefault, outputDetail(d), Palette.Sound, !busy);
    }
}

function renderLevel() {
    if (!level) return;
    const isVol = screen === Screen.VolumeLevel;
    text(lblStep).textContent = isVol ? '3 / 3   음량' : '3 / 3   밝기';
    const cur = shownLevel;
    const now = cur < 0 ? '' : (isVol && muted ? '  ·  음소거 중' : '  ·  지금 ' + cur);
    text(lblQuestion).textContent = level.title + now;
    arrangeCards(3);
    for (let i = 0; i < 3; i++) {
        const v = level.presets[i];
        const isNow = cur === v && !(isVol && muted);
        cards[i].set(String(i + 1), level.presetNames[i], level.kind + ' ' + v,
            isNow ? level.accent : Palette.TextDim, isNow, isNow ? '지금 이 값' : '', level.accent, !busy);
    }
}

function renderAdvanced() {
    if (!level) return;
    text(lblStep).textContent = '3 / 3   고급 설정';
    text(lblQuestion).textContent = level.title;
    arrangeCards(0);
    sliderTitle.textContent = level.kind;
    // 막대 색을 기능 색(밝기 노랑 / 음량 보라)으로
    document.documentElement.style.setProperty('--accent', level.accent);
    showSliderValue(Math.max(0, shownLevel));
}

function showSliderValue(v: number) {
    sliderValue.textContent = String(v);
    slider.value = String(v);
    slider.style.setProperty('--fill', v + '%');
    if (document.activeElement !== txtValue) txtValue.value = String(v);
}

// ================= 요약 글자 =================

const sidesIn = (wantOn: boolean) =>
    [...powers.entries()].filter(([, p]) => p > 0 && (p === 1) === wantOn).map(([s]) => s).sort();

function powerSummary(forOff: boolean) {
    if (!loaded) return '상태 확인 중…';
    if (sides.size === 0) return '연결된 모니터 없음';
    const n = sidesIn(forOff).length;
    if (n === 0) return forOff ? '모두 꺼져 있음' : '모두 켜져 있음';
    return (forOff ? '켜진 모니터 ' : '꺼진 모니터 ') + n + '대';
}

const powerSummarySides = (forOff: boolean) => !loaded ? '' : sidesIn(forOff).map(Names.monitor).join(' · ');

function nothingToDo(on: boolean) {
    if (!loaded || sides.size === 0) return false;
    for (const side of sides.keys()) {
        const p = powers.get(side);
        if (p === undefined || !PowerRule.alreadyInState(p, on)) return false;
    }
    return true;
}

function defaultOutputShort() {
    if (!loaded) return '';
    const d = outputs.find(o => o.isDefault);
    return d ? Names.output(d) : '출력 장치 없음';
}

// 출력 장치 카드 순서: 왼쪽 모니터 · 노트북 · 오른쪽 모니터 · 그 밖 (같은 순위 안에서는 운영체제 순서 유지)
const rank = (d: OutputDevice) => d.side === 1 ? 0 : d.isBuiltIn ? 1 : d.side === 2 ? 2 : 3;
const sortOutputs = (list: OutputDevice[]) => list.map((d, i) => ({ d, i })).sort((a, b) => rank(a.d) - rank(b.d) || a.i - b.i).map(x => x.d);

// ================= 선택 =================

function choose(n: number, fromKeyboard: boolean) {
    if (busy || n < 1 || n > 3) return;
    const card = cards[n - 1];
    if (!card.visible) return;
    if (card.isBlocked) { refuse(n); return; }
    if (!card.cardEnabled) return;
    if (fromKeyboard) card.flash();

    switch (screen) {
        case Screen.Mode: showScreen(n === 1 ? Screen.PowerAction : n === 2 ? Screen.BrightTarget : Screen.SoundKind); break;
        case Screen.PowerAction: turnOn = n === 1; showScreen(Screen.PowerSide); break;
        case Screen.PowerSide: void executePower(n, turnOn); break;
        case Screen.BrightTarget: enterLevel(brightnessTarget(BrightOrder[n - 1]), Screen.BrightLevel); break;
        case Screen.SoundKind:
            if (n === 1) enterLevel(volumeTarget(), Screen.VolumeLevel);
            else { outputPage = 0; showScreen(Screen.Output); }
            break;
        case Screen.BrightLevel: case Screen.VolumeLevel: if (level) setLevel(level.presets[n - 1]); break;
        case Screen.Output: void switchOutput(n - 1); break;
    }
}

// ================= 밝기·음량 =================

function brightnessTarget(key: number): LevelTarget {
    return {
        title: Names.target(key) + ' 밝기', kind: '밝기', accent: Palette.Light, presets: BrightPresets, presetNames: BrightNames,
        read: () => device.call('readBright', key),
        write: v => device.call('setBright', key, v),
        current: () => brights.get(key) ?? -1,
        store: v => { brights.set(key, v); },
        pending: -1, written: -1
    };
}

function volumeTarget(): LevelTarget {
    return {
        title: '음량', kind: '음량', accent: Palette.Sound, presets: VolumePresets, presetNames: VolumeNames,
        read: () => device.call('getVolume'),
        write: v => device.call('setVolume', v),   // 음량을 고르면 음소거도 풀린다
        current: () => volume,
        store: v => { volume = v; muted = false; },
        pending: -1, written: -1
    };
}

function enterLevel(t: LevelTarget, s: Screen) {
    level = t;
    shownLevel = t.current();
    t.pending = t.written = shownLevel;
    showScreen(s);
}

function openAdvanced() {
    if (!isLevelScreen() || !level) return;
    advancedFrom = screen;
    showScreen(Screen.Advanced);
    slider.focus();
}

const nudge = (dir: number) => setLevel(Math.max(0, shownLevel) + dir * stepSize);

function applyTypedValue() {
    const v = Number(txtValue.value);
    if (/^\d{1,3}$/.test(txtValue.value) && v <= 100) { setLevel(v); slider.focus(); }
    else showMessage('0 ~ 100 사이 숫자를 넣어 주세요', Palette.Warn, true);
}

function applyStep() {
    const v = Number(txtStep.value);
    if (/^\d{1,3}$/.test(txtStep.value) && v >= 1 && v <= 100) stepSize = v;
    else showMessage('단위는 1 ~ 100 사이로 넣어 주세요', Palette.Warn, true);
    txtStep.value = String(stepSize);
}

// 화면은 바로 바꾸고, 장치에는 마지막 값만 차례로 쓴다 (막대를 끄는 동안 명령이 쌓이지 않도록)
function setLevel(v: number) {
    if (!level) return;
    v = Math.max(0, Math.min(100, Math.round(v)));
    shownLevel = v;
    if (screen === Screen.Advanced) showSliderValue(v);
    else if (isLevelScreen()) renderLevel();
    level.pending = v;
    if (!writing) void startWriter(level);
}

// 한 번에 하나의 대상만 쓴다 (장치 명령이 겹치지 않도록). 끝나면 지금 화면의 대상에 남은 값이 있는지 보고 이어서 쓴다.
async function startWriter(t: LevelTarget) {
    writing = true;
    let failed = false, last = -1;
    try {
        while (t.pending !== t.written) {
            const want = t.pending;
            if (!(await t.write(want))) { failed = true; break; }
            t.written = want;
            last = want;
            await wait(120);   // DDC/CI 명령 사이 쉬는 시간
        }
    } catch { failed = true; }
    let read = -1;
    if (!failed) {
        read = await t.read().catch(() => -1);
        if (last >= 0 && read >= 0 && read !== last) {   // 명령이 묻혔으면 한 번 더
            await wait(150); await t.write(last).catch(() => false); await wait(150);
            read = await t.read().catch(() => -1);
        }
    }

    writing = false;
    const here = level === t;   // 쓰는 동안 다른 대상으로 옮겨 갔으면 이 대상의 결과는 화면 값에 섞지 않는다
    if (failed) {
        t.pending = t.written;
        showMessage(t.title + ' — 응답이 없어요. 다시 시도해 주세요.', Palette.Warn, true);
    } else if (last >= 0) {
        t.store(read >= 0 ? read : last);
        if (here && screen !== Screen.Advanced) showMessage('✓  ' + t.kind + ' ' + (read >= 0 ? read : last), t.accent, true);
    }
    if (level && level.pending !== level.written) { void startWriter(level); return; }
    if (here && !failed && read >= 0) shownLevel = read;
    render();
}

async function toggleMute() {
    if (busy || volume < 0) return;
    const target = !muted;
    const ok = await device.call('setMute', target).catch(() => false);
    if (ok) { muted = target; showMessage(target ? '음소거했어요' : '✓  음소거를 풀었어요', Palette.Sound, true); }
    else showMessage('음소거를 바꾸지 못했어요', Palette.Warn, true);
    render();
}

// ================= 출력 장치 =================

async function switchOutput(index: number) {   // index: 지금 보이는 쪽에서의 카드 번호 (0~2)
    const d = pageOutputs()[index];
    if (!d) return;
    const name = Names.output(d);
    if (d.isDefault) { showMessage('이미 ' + name + Names.ro(name) + ' 나오고 있어요', Palette.TextDim, true); return; }

    busy = true;
    const card = cards[index];
    card.setBusy(true);
    show(lblBack, false);
    const ok = await device.call('setOutput', d.id).catch(() => false);
    const list = await device.call('listOutputs').catch(() => outputs);
    busy = false;
    card.setBusy(false);
    outputs = sortOutputs(list);
    if (ok) showMessage('✓  소리를 ' + name + Names.ro(name) + ' 바꿨어요', Palette.On, true);
    else showMessage('출력 장치를 바꾸지 못했어요', Palette.Warn, true);
    render();
    refreshAll();
}

// ================= 전원 =================

// 이미 원하는 상태인 전원 작업: 카드를 흔들고 주황 안내, 실행하지 않는다
function refuse(n: number) {
    cards[n - 1].shake();
    device.beep();
    const msg = screen === Screen.PowerAction
        ? (n === 1 ? '모든 모니터가 이미 켜져 있어요' : '모든 모니터가 이미 꺼져 있어요')
        : Names.monitor(n) + '는 이미 ' + (turnOn ? '켜져' : '꺼져') + ' 있어요';
    showMessage('✕  ' + msg + '  ·  실행하지 않았어요', Palette.Warn, true);
}

async function executePower(sideNo: number, on: boolean) {
    busy = true;
    show(lblBack, false);
    const chosen = cards[sideNo - 1];
    cards[sideNo === 1 ? 1 : 0].disable();   // 처리하는 동안 다른 카드는 못 누르게
    chosen.setBusy(true);
    const name = Names.monitor(sideNo);
    showMessage(name + '를 ' + (on ? '켜는' : '끄는') + ' 중…  잠시만 기다려 주세요', Palette.TextDim, false);

    // 장치 스레드가 모니터가 새 상태를 알려 줄 때까지 기다렸다가 답한다 (켠 직후 몇 초간은 DDC 응답이 없다)
    const r = await device.call('power', sideNo, on).catch(() => ({ found: true, already: false, ok: false, power: -1 }));
    if (r.found && r.power >= 0) powers.set(sideNo, r.power);   // 아래 refreshAll 이 잠깐 못 읽어도 이 값이 남는다
    await wait(300);

    busy = false;
    chosen.setBusy(false);
    if (!r.found) showMessage(name + '를 찾지 못했어요.', Palette.Warn, true);
    else if (r.already) showMessage('✕  ' + name + '는 이미 ' + (on ? '켜져' : '꺼져') + ' 있어요  ·  실행하지 않았어요', Palette.Warn, true);
    // 성공은 명령을 보낸 것이 아니라, 다시 읽은 상태가 원하는 상태일 때만 (Codex 검토 6번)
    else if (r.ok && PowerRule.alreadyInState(r.power, on)) showMessage('✓  ' + name + '를 ' + (on ? '켰어요.' : '껐어요.'), on ? Palette.On : Palette.Text, true);
    else if (r.ok && r.power < 0) showMessage(name + '에 ' + (on ? '켜기' : '끄기') + ' 명령은 보냈지만 상태를 확인하지 못했어요.', Palette.Warn, true);
    else if (r.ok) showMessage(name + '에 명령을 보냈지만 아직 ' + (on ? '켜지지' : '꺼지지') + ' 않았어요. 다시 시도해 주세요.', Palette.Warn, true);
    else showMessage(name + '가 응답하지 않았어요. 다시 시도해 주세요.', Palette.Warn, true);
    showScreen(Screen.Mode);
    refreshAll();
}

// ================= 최대 절전 · 잠자기 =================

// 첫 화면 버튼: 확인 없이 바로 실행. Windows 는 깨어난 뒤에 답이 돌아온다.
async function doSleep() {
    if (busy || screen !== Screen.Mode) return;
    busy = true;
    render();
    showMessage(info.sleepBusy, Palette.TextDim, false);
    const ok = await device.call('sleep').catch(() => false);
    busy = false;
    if (ok) showMessage(info.sleepOk, Palette.On, true);
    else showMessage(info.sleepFail, Palette.Warn, true);
    render();
    refreshAll();
}

// ================= 상태 새로 읽기 =================

function refreshAll() {
    if (refreshing || busy || writing || !info) return;
    refreshing = true;
    device.call('snapshot').then(snap => {
        sides = new Map(snap.sides.map(s => [s.side, s]));
        powers = new Map(Object.entries(snap.powers).map(([k, v]) => [Number(k), v]));
        if (!writing) brights = new Map(Object.entries(snap.brights).map(([k, v]) => [Number(k), v]));
        outputs = sortOutputs(snap.outputs);
        volume = snap.volume;
        muted = snap.muted;
    }).catch(() => { /* 읽지 못한 것은 '응답 없음'으로 */ }).finally(() => {
        refreshing = false;
        loaded = true;
        if (!writing && level && isLevelScreen()) shownLevel = level.current();
        updateChip(chipLeft, 1);
        updateChip(chipRight, 2);
        if (!busy && screen !== Screen.Advanced) render();
    });
}

function updateChip(chip: Chip, side: number) {
    if (!sides.has(side)) chip.set(Names.monitor(side), '연결 안 됨', Palette.TextFaint);
    else {
        const p = powers.get(side);
        if (p !== undefined) chip.set(Names.monitor(side), PowerRule.text(p), stateColor(p));
    }
}

// ================= 시작 =================

async function start(tries = 3) {
    try {
        info = await device.call('info');
    } catch (e) {
        // 장치 담당 스레드를 띄우지 못함: 두 번 더 해 보고, 그래도 안 되면 안내만 남긴다 ('확인 중…'에 멈추지 않도록)
        if (tries > 1) { await wait(1500); return start(tries - 1); }
        chipLeft.set(Names.monitor(1), '응답 없음', Palette.Warn);
        chipRight.set(Names.monitor(2), '응답 없음', Palette.Warn);
        showMessage('장치를 불러오지 못했어요. 앱을 다시 켜 주세요.', Palette.Warn, false);
        return;
    }
    const [major, minor] = (await device.appVersion()).split('.').map(Number);
    document.title = `깜빡이 TS V_${major}${minor > 0 ? '.' + minor : ''} · ${info.label}`;
    btnSleep.textContent = info.sleepLabel;
    showScreen(Screen.Mode);
    refreshAll();
}

void start();
