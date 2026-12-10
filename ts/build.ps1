# 깜빡이 TS 판 만들기 · 설치 (이 Windows PC 에서)
#   .\build.ps1          Windows 앱 설치(패치) + Mac zip 만들기
#   .\build.ps1 win      Windows 만     .\build.ps1 mac   Mac zip 만     .\build.ps1 demo   가짜 장치로 화면만 띄우기
#
# 빌드 도구(node_modules, 약 300MB)와 중간 결과는 OneDrive 밖의 작업 폴더(%USERPROFILE%\.blink-build)에 둔다.
# Electron 은 44 를 쓴다: 45 는 이 PC 의 Windows(10.0.26300)에서 화면 프로세스가 바로 멈춘다 (2026-12-09 확인).
# Windows 앱은 %USERPROFILE%\Programs\깜빡이 TS 에 설치되고, 실행 중이면 닫고 덮어쓴 뒤 다시 켠다.
# Mac zip 은 이 폴더의 dist\깜빡이_TS_mac.zip
param([ValidateSet('all', 'win', 'mac', 'demo')][string]$What = 'all')
# npm·node 는 경고를 stderr 로 내보내므로 'Stop' 으로 두지 않는다. 실패는 아래에서 $LASTEXITCODE 로 확인한다.
$ErrorActionPreference = 'Continue'
$src = Split-Path -Parent $MyInvocation.MyCommand.Path
$blink = Split-Path -Parent $src                       # app.ico / app.icns 가 있는 폴더
$ws = Join-Path $env:USERPROFILE '.blink-build'
$appName = '깜빡이 TS'
$installDir = Join-Path $env:USERPROFILE "Programs\$appName"
if (-not (Get-Command node -ErrorAction SilentlyContinue)) { throw "Node.js 가 필요합니다 (winget install OpenJS.NodeJS.LTS)" }

# 아이콘이 make_icon.ps1 보다 오래됐으면 다시 만든다
$ico = Join-Path $blink 'app.ico'
if (-not (Test-Path $ico) -or (Get-Item (Join-Path $blink 'make_icon.ps1')).LastWriteTime -gt (Get-Item $ico).LastWriteTime) { & (Join-Path $blink 'make_icon.ps1') }

# 1) 소스를 작업 폴더로 (node_modules·build 는 그대로 둔다)
New-Item -ItemType Directory -Force $ws | Out-Null
robocopy $src $ws /MIR /XD node_modules build dist /NFL /NDL /NJH /NJS /NP | Out-Null
if ($LASTEXITCODE -ge 8) { throw "소스 복사 실패 (robocopy $LASTEXITCODE)" }

Push-Location $ws
try {
    # 2) 패키지: package-lock.json 이 바뀌었을 때만 다시 설치
    $lockHash = (Get-FileHash (Join-Path $ws 'package-lock.json')).Hash
    $stamp = Join-Path $ws 'node_modules\.lock-hash'
    if (-not (Test-Path $stamp) -or (Get-Content $stamp) -ne $lockHash) {
        Write-Host '· 패키지 설치 (npm ci)'
        # 설치 스크립트는 돌리지 않는다: koffi 는 플랫폼별 패키지에 실행 파일이 이미 있고, Electron 은 아래 install-electron 으로 받는다
        npm ci --no-audit --no-fund --ignore-scripts
        if ($LASTEXITCODE -ne 0) { throw 'npm ci 실패' }
        npx install-electron
        $lockHash | Out-File $stamp -Encoding ascii
    }

    if ($What -eq 'demo') {
        node tools/build.mjs compile --icons $blink
        if ($LASTEXITCODE -ne 0) { throw '컴파일 실패' }
        npx electron . --demo
        return
    }

    # 3) 빌드
    node tools/build.mjs $What --icons $blink --out (Join-Path $src 'dist')
    if ($LASTEXITCODE -ne 0) { throw '빌드 실패' }

    # 4) Windows 앱 설치 (패치): 실행 중이면 닫고 덮어쓴 뒤 다시 켠다
    if ($What -in 'all', 'win') {
        $built = Join-Path $ws "build\out\$appName-win32-x64"
        $exe = Join-Path $installDir "$appName.exe"
        $running = @(Get-Process -ErrorAction SilentlyContinue | Where-Object { $_.Path -and $_.Path.StartsWith($installDir + '\') })
        if ($running.Count -gt 0) {
            $running | ForEach-Object { [void]$_.CloseMainWindow() }
            Start-Sleep -Milliseconds 1500
            Get-Process -ErrorAction SilentlyContinue | Where-Object { $_.Path -and $_.Path.StartsWith($installDir + '\') } | Stop-Process -Force
            Start-Sleep -Milliseconds 500
        }
        New-Item -ItemType Directory -Force $installDir | Out-Null
        robocopy $built $installDir /MIR /NFL /NDL /NJH /NJS /NP | Out-Null
        if ($LASTEXITCODE -ge 8) { throw "설치 복사 실패 (robocopy $LASTEXITCODE)" }

        # 바로가기: blink\ts\깜빡이 TS.lnk (작업 표시줄 고정은 실행 중인 아이콘에서)
        $sh = New-Object -ComObject WScript.Shell
        $lnk = $sh.CreateShortcut((Join-Path $src "$appName.lnk"))
        $lnk.TargetPath = $exe
        $lnk.WorkingDirectory = $installDir
        $lnk.IconLocation = "$exe,0"
        $lnk.Save()

        $size = (Get-ChildItem $installDir -Recurse -File | Measure-Object Length -Sum).Sum / 1MB
        Write-Host ("· Windows 설치: {0} ({1:N0} MB)" -f $installDir, $size)
        if ($running.Count -gt 0) { Start-Process $exe; Write-Host '· 실행 중이던 앱을 새 버전으로 다시 켰어요' }
    }
} finally { Pop-Location }

# 5) package-lock.json 을 소스 폴더로 (버전 고정 기록)
Copy-Item (Join-Path $ws 'package-lock.json') (Join-Path $src 'package-lock.json') -Force
exit 0
