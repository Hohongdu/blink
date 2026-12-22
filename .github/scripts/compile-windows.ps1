# 깜빡이 Windows 판 컴파일 확인 (CI · 로컬 공용). 장치에는 아무것도 보내지 않고, 깜빡이.exe 도 건드리지 않는다.
#   - 컴파일러는 build.ps1 과 같은 .NET Framework 4 csc.exe → C# 5 를 넘는 문법은 여기서 실패한다.
#   - 파일 목록은 build.ps1 에서 읽는다 (목록을 두 곳에 두지 않음).
#   - 루트의 SideMonitorSwitch*.cs 가 build.ps1 목록에 빠져 있으면 실패한다.
#   - 경고도 실패로 본다 (/warnaserror+).
# 로컬에서:  powershell -ExecutionPolicy Bypass -File .github\scripts\compile-windows.ps1
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent (Split-Path -Parent $PSScriptRoot)
$csc = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
if (-not (Test-Path $csc)) { throw "csc.exe 를 찾지 못했습니다: $csc" }

# build.ps1 의 실제 '& $csc ...' 호출 인자에서 소스 파일 목록을 뽑는다.
# 글자 검색이 아니라 PowerShell 구문 트리(AST)를 쓴다 → 주석(줄 끝 주석 포함)에 적힌 파일 이름은 들어가지 않는다 (CodeRabbit #20).
$tokens = $null; $errs = $null
$ast = [System.Management.Automation.Language.Parser]::ParseFile((Join-Path $root 'build.ps1'), [ref]$tokens, [ref]$errs)
if ($errs.Count -gt 0) { throw ("build.ps1 을 읽지 못했습니다: " + $errs[0].Message) }
$cscCalls = @($ast.FindAll({ param($n)
        $n -is [System.Management.Automation.Language.CommandAst] -and
        $n.CommandElements[0] -is [System.Management.Automation.Language.VariableExpressionAst] -and
        $n.CommandElements[0].VariablePath.UserPath -eq 'csc' }, $true))
if ($cscCalls.Count -ne 1) { throw "build.ps1 에서 '& `$csc' 호출을 하나만 찾아야 하는데 $($cscCalls.Count)개입니다" }
$files = @($cscCalls[0].CommandElements | Select-Object -Skip 1 |
        Where-Object { $_ -is [System.Management.Automation.Language.StringConstantExpressionAst] -and $_.Value -match '^SideMonitorSwitch[\w.]*\.cs$' } |
        ForEach-Object { $_.Value } | Select-Object -Unique)
if ($files.Count -eq 0) { throw 'build.ps1 의 csc 호출에서 소스 파일을 찾지 못했습니다' }

$onDisk = @(Get-ChildItem $root -Filter 'SideMonitorSwitch*.cs' | ForEach-Object { $_.Name })
$missing = @($onDisk | Where-Object { $files -notcontains $_ })
if ($missing.Count -gt 0) { throw ("build.ps1 컴파일 목록에 빠진 파일: " + ($missing -join ', ')) }
$gone = @($files | Where-Object { $onDisk -notcontains $_ })
if ($gone.Count -gt 0) { throw ("build.ps1 목록에 있지만 없는 파일: " + ($gone -join ', ')) }

$out = Join-Path ([IO.Path]::GetTempPath()) 'kkambbagi_ci.exe'
"컴파일: $($files.Count)개 파일 → $out"
Push-Location $root
try {
    & $csc /nologo /target:winexe /optimize+ /codepage:65001 /warnaserror+ `
        "/out:$out" /win32icon:app.ico /resource:app.ico,app.ico `
        /r:System.dll /r:System.Drawing.dll /r:System.Windows.Forms.dll /r:System.Management.dll `
        $files
    $code = $LASTEXITCODE
} finally { Pop-Location }
if ($code -ne 0) { throw "컴파일 실패 (exit $code)" }

$ver = (Get-Item $out).VersionInfo.FileVersion
"성공: 버전 $ver"
Remove-Item $out -Force

# 장치 서비스 시험 (V_3.0): 앱 소스 + tests\DeviceTests.cs 를 콘솔 exe 로 묶어 가짜 장치로 돌린다.
#   실제 모니터 · 소리에는 아무것도 보내지 않는다. 시험 exe 는 임시 폴더에 만든다 (퇴근 시험이 exe 옆에 장면 파일을 쓰므로).
$testDir = Join-Path ([IO.Path]::GetTempPath()) ('kkambbagi_tests_' + [Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $testDir | Out-Null
$testExe = Join-Path $testDir 'DeviceTests.exe'
"시험 컴파일: tests\DeviceTests.cs"
Push-Location $root
try {
    & $csc /nologo /target:exe /codepage:65001 /warnaserror+ /main:SideMonitorSwitch.DeviceTests `
        "/out:$testExe" `
        /r:System.dll /r:System.Core.dll /r:System.Drawing.dll /r:System.Windows.Forms.dll /r:System.Management.dll `
        $files tests\DeviceTests.cs
    $code = $LASTEXITCODE
} finally { Pop-Location }
if ($code -ne 0) { Remove-Item $testDir -Recurse -Force; throw "시험 컴파일 실패 (exit $code)" }

$prevEnc = [Console]::OutputEncoding
[Console]::OutputEncoding = New-Object Text.UTF8Encoding($false)   # 시험 결과 한국어가 깨지지 않게
try { & $testExe; $code = $LASTEXITCODE } finally { [Console]::OutputEncoding = $prevEnc }
Remove-Item $testDir -Recurse -Force
if ($code -ne 0) { throw "장치 서비스 시험 실패 (exit $code)" }
