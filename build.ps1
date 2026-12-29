# 깜빡이 빌드(패치): 소스 3개 + app.ico → 깜빡이.exe 를 같은 이름으로 덮어쓴다.
#   - 실행 파일 이름은 버전이 바뀌어도 늘 깜빡이.exe → 작업 표시줄 고정·바로가기가 그대로 새 버전을 연다.
#   - 버전은 SideMonitorSwitch.cs 의 AssemblyVersion 한 곳에서만 바꾼다 (창 제목 "깜빡이 V_1.2" 도 거기서 만들어진다).
#   - 버전을 올리면 버전_기록.md / 작업_내역.md 에 기록한다.
# Windows 기본 .NET Framework 4 컴파일러(csc.exe)를 써서 따로 설치할 것이 없다.
$ErrorActionPreference = 'Stop'
$here = Split-Path -Parent $MyInvocation.MyCommand.Path
$csc = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
if (-not (Test-Path $csc)) { throw "csc.exe를 찾지 못했습니다: $csc" }

$exe  = Join-Path $here '깜빡이.exe'
$temp = Join-Path $here '깜빡이.new.exe'
$ico  = Join-Path $here 'app.ico'

# 1) 아이콘: 없거나 make_icon.ps1 이 더 새로우면 다시 만든다
if (-not (Test-Path $ico) -or (Get-Item (Join-Path $here 'make_icon.ps1')).LastWriteTime -gt (Get-Item $ico).LastWriteTime) {
    & (Join-Path $here 'make_icon.ps1')
}

# 2) 임시 파일로 먼저 컴파일 → 실패해도 지금 쓰는 깜빡이.exe 는 그대로 남는다
if (Test-Path $temp) { Remove-Item $temp -Force }
# 폴더 이름의 띄어쓰기("바탕 화면") 때문에 아이콘·리소스는 폴더 안에서 상대 경로로 넘긴다
Push-Location $here
try {
    & $csc /nologo /target:winexe /optimize+ /codepage:65001 `
        /out:깜빡이.new.exe /win32icon:app.ico /resource:app.ico,app.ico `
        /r:System.dll /r:System.Drawing.dll /r:System.Windows.Forms.dll /r:System.Management.dll `
        SideMonitorSwitch.cs SideMonitorSwitch.Audio.cs SideMonitorSwitch.Ui.cs SideMonitorSwitch.Scene.cs SideMonitorSwitch.Tray.cs SideMonitorSwitch.Mini.cs SideMonitorSwitch.Hotkey.cs SideMonitorSwitch.Schedule.cs SideMonitorSwitch.Setup.cs SideMonitorSwitch.Controls.cs SideMonitorSwitch.Devices.cs SideMonitorSwitch.Service.cs SideMonitorSwitch.Battery.cs
} finally { Pop-Location }
if ($LASTEXITCODE -ne 0) { if (Test-Path $temp) { Remove-Item $temp -Force }; throw "빌드 실패 (exit $LASTEXITCODE) - 기존 깜빡이.exe 는 바뀌지 않았습니다" }

# 3) 실행 중인 깜빡이를 닫고 새 파일로 교체(패치), 실행 중이었으면 다시 켠다
$running = @(Get-Process -ErrorAction SilentlyContinue | Where-Object { $_.Path -eq $exe })
# V_1.9 부터 X 단추는 트레이로 숨기기만 하므로, 먼저 'quit' 신호로 끄고 (V_1.8 이하는 몰라서 그냥 넘어감) 안 되면 예전 방법
foreach ($p in $running) {
    Start-Process $exe -ArgumentList 'quit' -WindowStyle Hidden -Wait -ErrorAction SilentlyContinue
    if (-not $p.WaitForExit(3000)) { $p.CloseMainWindow() | Out-Null; if (-not $p.WaitForExit(3000)) { $p.Kill() } }
}
Move-Item $temp $exe -Force

$ver = (Get-Item $exe).VersionInfo.FileVersion
"패치 완료: $exe  (버전 $ver)"
if ($running.Count -gt 0) { Start-Process $exe; "다시 실행했습니다." }
