# AGENTS.md — 깜빡이 작업 · 교차 검증 안내

이 문서는 이 저장소를 다루는 AI 에이전트(Codex · Claude Code)가 함께 읽는 전달 사항입니다.
**Codex 는 PR 을 검토할 때 아래 "Review guidelines" 를 따르고, 모든 검토 글은 한국어로 써 주세요.**

## 1. 무엇을 만드는가

깜빡이는 노트북 양옆 모니터 두 대와 소리를 한 화면에서 다루는 개인용 도구입니다.

| 판 | 위치 | 기술 | 상태 |
|---|---|---|---|
| Windows | 저장소 루트 `SideMonitorSwitch*.cs` | C# WinForms, .NET Framework 4 `csc.exe` (C# 5) | 주로 쓰는 판, V_2.x |
| Mac | `mac/` | C# Avalonia | 실제 Mac 에서 아직 확인하지 못함 |
| TypeScript | `ts/` | Electron (44 고정) | 장치 제어는 worker, 렌더러는 preload 의 `window.device` 로만 |

Windows 판 파일 나눔:

| 파일 | 맡은 일 |
|---|---|
| `SideMonitorSwitch.cs` | 진입점 · 버전(AssemblyVersion) · DDC/CI · WMI 밝기 · 모니터 찾기(`EnumMonitors` · `SidesFrom`) |
| `.Ui.cs` | `Theme`(색 · 밝게/어둡게) · 대시보드 큰 창 · 타일 · 메뉴 렌더러 |
| `.Controls.cs` | 직접 그린 단추 · 체크 · 선택 막대 · −/+ 조절기 · 어두운 말풍선 |
| `.Mini.cs` | 미니 위젯 · 트레이 팝업 · `MiniSettings`(레지스트리) |
| `.Tray.cs` | 트레이 아이콘 · 메뉴 · Copilot 키 퇴근 카운트다운 |
| `.Scene.cs` | 퇴근(저장 → 모니터 끄기 → 음소거 → 최대 절전) · 작업 시작(되돌리기) |
| `.Schedule.cs` | 시간대 자동 밝기 |
| `.Setup.cs` | 처음 설정 마법사(모니터 자리 정하기) |
| `.Hotkey.cs` | 전역 단축키 Ctrl+Alt+← ↓ → |
| `.Audio.cs` | Core Audio 음량 · 음소거 · 출력 장치 |
| `.Devices.cs` | 장치 경계 `IDevices` · `RealDevices` (V_3): 서비스 · 장면은 장치를 이것으로만 만짐 |
| `.Service.cs` | 장치 서비스 `DeviceService`(작업 스레드 하나 + 명령 대기열) · 상태 한 장 `DeviceSnapshot` (V_3) |
| `.Battery.cs` | 배터리 충전 한도 80 · 100 (V_3.3): HP BIOS 설정(WMI), 바꿀 때만 자기 자신을 관리자로 실행(`battery-apply`) |
| `tests\DeviceTests.cs` | 가짜 장치 시험 (exe 에 들어가지 않음, `compile-windows.ps1` 이 묶어 돌림) |

설정은 `HKCU\Software\Kkambbagi` 에 DWORD/문자열로 저장합니다. 단, "Windows 시작 때 실행"만은 `HKCU\Software\Microsoft\Windows\CurrentVersion\Run` 의 값으로 저장합니다 (`Tray.cs` `AutoStart`). 네트워크로는 아무것도 보내지 않습니다.

## 2. 반드시 지킬 것

1. **모니터 끄기는 DDC 전원 대기 `04` 만** 씁니다. `05`(완전히 끔)는 깜빡이 · 모니터 버튼으로 다시 켤 수 없어 쓰지 않습니다.
2. **장치 상태를 바꾸는 시험(전원 · 밝기 · 음량 · 음소거 · BIOS 충전 한도)은 사용자 허락을 받은 뒤에만** 하고, 끝나면 원래대로 되돌립니다. 읽기와 화면 그림 확인은 괜찮습니다.
3. **Windows 판은 C# 5 문법만** 씁니다 (.NET Framework 4 기본 `csc.exe`). Mac 판(`mac/`)은 .NET 8 · 최신 C# 이라 이 제한이 없습니다. `?.` · `$"..."` · `nameof` · `=>` 본문 멤버 · 속성 초기값은 컴파일되지 않습니다. 람다 · LINQ 는 됩니다.
4. 백그라운드 스레드에서 컨트롤을 만지지 않습니다. 작업 스레드 → UI 는 `OnUi`(BeginInvoke) 로만 넘깁니다. 장치 읽기 · 쓰기(DDC · WMI · Core Audio)는 UI 스레드에서 하지 않습니다. **V_3 부터 장치 명령은 `DeviceService` 에 보내고(작업 스레드 하나에서 차례로), 화면은 스냅숏(`snap`)만 읽습니다.** 예외는 배터리 충전 한도(V_3.3) 하나로, 승인 창이 몇 분이고 떠 있을 수 있어 대기열을 막지 않게 따로 도는 스레드 + 관리자 프로세스에서 BIOS 를 바꿉니다.
5. 화면 크기는 **설계 단위 × 배율**(`S()` · `R()` · `u`)로 계산합니다. 픽셀 숫자를 직접 쓰지 않습니다.
6. 색은 `Theme` 에서만 가져옵니다 (V_2.16 부터 밝게/어둡게 두 벌). 창 밖 객체에 `Color` 를 저장해 두면 화면 모양을 바꿔도 옛 색이 남습니다 → 쓸 때마다 `Theme` 에서 읽습니다.
7. 개인 정보(이메일 등)를 코드 · 문서 · 외부 요청에 넣지 않습니다.

## 3. 빌드 · 확인

- 빌드 + 설치본 패치: `build.ps1` (Windows PowerShell). 컴파일 → 실행 중인 깜빡이에 종료 신호 → `깜빡이.exe` 를 같은 이름으로 덮어쓰기 → 다시 실행.
- 컴파일만 확인: `powershell -ExecutionPolicy Bypass -File .github\scripts\compile-windows.ps1` (`깜빡이.exe` 는 건드리지 않음).
- **컴파일 확인 CI**: PR · main 푸시마다 GitHub Actions(`.github/workflows/compile.yml`)가 세 판을 컴파일만 합니다 — Windows 는 `.github/scripts/compile-windows.ps1`(C# 5 · build.ps1 목록 · 경고도 실패 · V_3 부터 가짜 장치 시험 `tests\DeviceTests.cs` 도 실행), Mac 은 `dotnet build`, TS 는 `tsc`. PR 을 열기 전 로컬에서 같은 스크립트로 먼저 확인합니다. CI 가 빨간불이면 검토보다 먼저 고칩니다.
- 동작 시험은 자동으로 하지 않습니다. 대신 다음으로 확인합니다.
  - 화면 그림: 창을 `PrintWindow` 로 떠서 봅니다. 반투명(layered) 위젯은 일반 화면 캡처에 잡히지 않습니다.
  - 시험 프로그램: `/main:` 으로 따로 진입점을 둔 작은 C# 파일을 함께 컴파일해, 반영(reflection)으로 내부 상태를 확인합니다 (장치에는 보내지 않음).
- **Claude 가 직접 확인하지 못하는 것** — 검토 때 코드로 더 꼼꼼히 봐 주세요.
  - 실제 마우스가 필요한 상태: 위젯 · 팝업의 마우스 올림 · 누름, 트레이 오른쪽 클릭 메뉴.
  - 시간이 걸리는 동작: 시간대 자동 밝기의 실제 전환, 최대 절전 뒤 저절로 깨기.
  - 실제 Mac 에서의 Mac 판 동작, 모니터 네 대 이상인 구성.

## 4. 버전 · 기록 · Git 규칙

- 버전은 판마다 따로 있습니다. 바꾼 판의 버전을 올려야 새로 빌드한 실행 파일에 반영됩니다.
  - Windows: `SideMonitorSwitch.cs` 의 `AssemblyVersion` · `AssemblyFileVersion` 두 줄 (창 제목 "깜빡이 V_2.17" 도 여기서 만들어짐).
  - Mac: `mac/Kkambbagi.Mac.csproj` 의 `<Version>` (`build_mac.ps1` 이 앱 번들 버전으로 씀).
  - TypeScript: `ts/package.json` 의 `version`.
- 실행 파일에 영향을 주는 변경마다 버전을 올리고 `버전_기록.md` · `작업_내역.md` · `기술_스택.md` 에 적습니다. 기록 내용은 실제 코드 변경과 맞아야 합니다.
- 버전 하나 = 브랜치 하나 = PR 하나 → `main` 에 merge commit. 커밋 메시지는 한국어.
- **합치기(merge)는 사용자가 정합니다.** 에이전트가 스스로 합치지 않습니다.

## 5. 교차 검증 흐름 (Claude Code ↔ Codex)

1. **Claude Code** 가 구현하고 빌드 · 확인한 뒤 PR 을 엽니다. PR 본문 "확인" 에 무엇을 어떻게 확인했는지, **확인하지 못한 것**을 적습니다.
2. **Codex** 가 PR 을 검토합니다 (PR 을 열 때 자동, 또는 `@codex review`). 지적이 없으면 요약 댓글에 지적 없음으로 끝납니다.
3. Claude Code 는 Codex 검토가 **끝난 것을 확인한 뒤** 지적마다 다음 중 하나를 합니다.
   - 고침 → 같은 PR 에 커밋하고 `@codex review` 로 다시 검토를 요청합니다.
   - 고치지 않음 → 그 지적 댓글에 이유를 답합니다 (예: 지금 장치 구성에서 생길 수 없음 + 왜 괜찮은지).
4. 지적 정리를 사용자에게 보고하고, 사용자가 합치라고 하면 합칩니다.
5. 이미 합친 PR 에서 놓친 지적이 나오면 다음 버전에서 모아 고치고, 원래 PR 번호를 기록에 남깁니다 (예: V_2.17 = #13 · #14 · #17 지적 4건).

CodeRabbit 도 #19 부터 검토합니다 (그 전에는 GitHub 앱 저장소 권한에 blink 가 빠져 있어 #1~#18 은 검토하지 않음). CodeRabbit 은 `.coderabbit.yaml` 설정을 따르고, `@coderabbitai review` 로 다시 요청합니다. 두 봇의 지적을 모두 위 3 처럼 처리합니다.

## Review guidelines

Codex 가 PR 을 검토할 때의 기준입니다. **검토 글은 한국어로** 써 주세요.

### 중점적으로 볼 것
- **장치 안전**: DDC 전원 `05` 사용, 사용자가 누르지 않았는데 전원 · 밝기 · 음량을 바꾸는 경로, 실패했을 때 장치를 어중간한 상태로 두는 경로. 퇴근 장면(`Scene.cs`)의 저장 → 끄기 → 절전 순서와 되돌리기.
- **스레드**: 장치 서비스 작업 스레드 밖에서 장치를 부르는 것(V_3), 내놓은 스냅숏을 고치는 것, 작업 스레드에서 컨트롤 접근, `BeginInvoke` 전에 손잡이(handle)가 없는 경우, 닫힌 창에 대한 호출, 타이머 · 훅 · `SystemEvents` 구독을 해제하지 않는 것.
- **P/Invoke**: 반환값 · 오류 처리, 핸들 해제(`DestroyPhysicalMonitors` 등), 구조체 크기, 저수준 키보드 훅이 오래 걸리거나 예외를 내는 것.
- **설정 · 저장값**: 사용자가 바꾸지 않았는데 저장값이 바뀌는 경로 (예: 범위 밖으로 잘려 저장), 레지스트리 값이 없을 때의 기본값, 처음 설정을 마치지 않았는데 `SetupDone` 이 켜지는 경로.
- **화면 모양(밝게/어둡게)**: 창 밖 객체에 저장된 `Color`, 흰 바탕에서 읽기 어려운 글자색, `Theme.Restyle` 이 놓치는 창.
- **배율 · 배치**: 설계 단위 대신 픽셀 숫자, 배율 1.0 · 1.5 · 2.0 에서 글자가 잘리거나 겹치는 것.
- **C# 5 호환 (Windows 판만)**: 저장소 루트 `SideMonitorSwitch*.cs` 에서 `csc.exe` (.NET 4) 로 컴파일되지 않는 문법. `mac/` 은 해당 없음.
- **기록 일치**: `버전_기록.md` · `작업_내역.md` · `기술_스택.md` 가 실제 변경과 다르게 적힌 것, 버전 번호가 코드와 다른 것.
- TypeScript 판: IPC 경계(렌더러가 `window.device` 밖으로 장치에 접근하는지), worker 가 죽었을 때 다시 시작하는지.

### 지적하지 않아도 되는 것
- 한국어 주석 · 한국어 UI 글자, 주석에 적힌 버전 표시(`(V_2.16)` 등).
- 동작 자동 시험이 없다는 것 자체 (WinForms 직접 그린 화면이라 위 3 의 방법으로 확인합니다. 컴파일은 CI 가 확인).
- 버전마다 브랜치 · PR 을 나누는 방식, `깜빡이.exe` 를 같은 이름으로 덮어쓰는 방식.
- Windows 판에서 C# 5 때문에 최신 문법을 쓰지 않은 것.

### 심각도
- **P0**: 모니터를 다시 켤 수 없게 하거나, 데이터 · 설정을 잃게 하거나, 앱이 꺼지는 것.
- **P1**: 사용자가 바로 겪는 잘못된 동작, 장치 상태를 뜻하지 않게 바꾸는 것.
- **P2**: 드문 조건에서만 생기는 잘못된 동작, 읽기 어려운 화면.
