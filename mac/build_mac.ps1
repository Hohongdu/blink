# 깜빡이 Mac 판 만들기 (이 Windows PC 에서): Apple Silicon 용 깜빡이.app → mac\dist\깜빡이_mac.zip
#   1) 아이콘(app.icns) 확인  2) osx-arm64 단일 실행 파일로 publish  3) .app 묶음 구성  4) 설치.sh 와 함께 zip
#   Mac 에서는 zip 을 풀고 터미널에서  bash 설치.sh  한 번 실행 (실행 권한·서명·응용 프로그램 폴더 복사)
$ErrorActionPreference = 'Stop'
$here = Split-Path -Parent $MyInvocation.MyCommand.Path
$root = Split-Path -Parent $here
$dotnet = (Get-Command dotnet -ErrorAction SilentlyContinue).Source
if (-not $dotnet) { $dotnet = 'C:\Program Files\dotnet\dotnet.exe' }
if (-not (Test-Path $dotnet)) { throw ".NET 8 SDK 가 필요합니다 (winget install Microsoft.DotNet.SDK.8)" }

# 1) 아이콘
$icns = Join-Path $root 'app.icns'
if (-not (Test-Path $icns) -or (Get-Item (Join-Path $root 'make_icon.ps1')).LastWriteTime -gt (Get-Item $icns).LastWriteTime) { & (Join-Path $root 'make_icon.ps1') }

# 2) publish (Apple Silicon, .NET 런타임 포함, 실행 파일 하나)
$pub = Join-Path $here 'bin\publish-osx-arm64'
if (Test-Path $pub) { Remove-Item $pub -Recurse -Force }
& $dotnet publish (Join-Path $here 'Kkambbagi.Mac.csproj') -c Release -r osx-arm64 --self-contained true `
    -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:DebugType=None -o $pub -v quiet
if ($LASTEXITCODE -ne 0) { throw "Mac 판 빌드 실패 (exit $LASTEXITCODE)" }

# 3) .app 묶음
$version = ([xml](Get-Content (Join-Path $here 'Kkambbagi.Mac.csproj') -Encoding UTF8)).Project.PropertyGroup.Version | Where-Object { $_ } | Select-Object -First 1
$dist = Join-Path $here 'dist'
$stage = Join-Path $dist 'stage'
# 지난 빌드가 중간에 멈춰 남은 stage 만 지운다. (예전에는 중괄호 위치 실수로 방금 만든 bin\publish-osx-arm64 까지 지워
# 다시 빌드하면 아래 복사에서 실패했다 — Codex 검토 3번. bin·obj 정리는 맨 끝에서 한다.)
if (Test-Path $stage) { Remove-Item $stage -Recurse -Force }
$app = Join-Path $stage '깜빡이.app'
New-Item -ItemType Directory -Force (Join-Path $app 'Contents\MacOS'), (Join-Path $app 'Contents\Resources') | Out-Null
Copy-Item (Join-Path $pub '*') (Join-Path $app 'Contents\MacOS') -Recurse
Copy-Item $icns (Join-Path $app 'Contents\Resources\app.icns')
$plist = @"
<?xml version="1.0" encoding="UTF-8"?>
<!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
<plist version="1.0">
<dict>
  <key>CFBundleName</key><string>깜빡이</string>
  <key>CFBundleDisplayName</key><string>깜빡이</string>
  <key>CFBundleIdentifier</key><string>local.blink.kkambbagi</string>
  <key>CFBundleExecutable</key><string>Kkambbagi</string>
  <key>CFBundleIconFile</key><string>app.icns</string>
  <key>CFBundlePackageType</key><string>APPL</string>
  <key>CFBundleShortVersionString</key><string>$version</string>
  <key>CFBundleVersion</key><string>$version</string>
  <key>LSMinimumSystemVersion</key><string>12.0</string>
  <key>NSHighResolutionCapable</key><true/>
</dict>
</plist>
"@
[IO.File]::WriteAllText((Join-Path $app 'Contents\Info.plist'), $plist.Replace("`r`n", "`n"), (New-Object Text.UTF8Encoding($false)))
Copy-Item (Join-Path $here '설치.sh') $stage

# 4) zip: 경로 구분은 반드시 '/' (Windows PowerShell 기본 zip 은 '\' 를 써서 Mac 에서 폴더가 깨진다), 한글 이름은 UTF-8
Add-Type -AssemblyName System.IO.Compression, System.IO.Compression.FileSystem
$zip = Join-Path $dist '깜빡이_mac.zip'
if (Test-Path $zip) { Remove-Item $zip -Force }
$fs = [IO.File]::Open($zip, 'CreateNew')
$archive = New-Object IO.Compression.ZipArchive($fs, [IO.Compression.ZipArchiveMode]::Create, $false, [Text.Encoding]::UTF8)
foreach ($file in Get-ChildItem $stage -Recurse -File) {
    $name = $file.FullName.Substring($stage.Length + 1).Replace('\', '/')
    [void][IO.Compression.ZipFileExtensions]::CreateEntryFromFile($archive, $file.FullName, $name, [IO.Compression.CompressionLevel]::Optimal)
}
$archive.Dispose(); $fs.Dispose()
Remove-Item $stage -Recurse -Force
# 바탕 화면(OneDrive 동기화) 용량을 아끼려고 중간 빌드 결과(수백 MB)는 지운다. 다음 빌드 때 다시 만들어진다.
foreach ($d in 'bin', 'obj') { $p = Join-Path $here $d; if (Test-Path $p) { Remove-Item $p -Recurse -Force } }
"Mac 판 완료: $zip  (버전 $version, $([Math]::Round((Get-Item $zip).Length / 1MB, 1)) MB)"