# 깜빡이 아이콘 만들기 → app.ico (Windows, 16·20·24·32·40·48·64·256 px) + app.icns (Mac, 32~1024 px)
# build.ps1 이 app.ico 를 실행 파일 안에 넣는다(/win32icon). 작업 표시줄 고정·바탕 화면 바로가기는 이 아이콘을 쓴다.
# 디자인(64칸 기준 좌표): 어두운 둥근 바탕 + 양옆 초록 사이드 모니터 + 가운데 흰 노트북 화면과 받침
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing
$here = Split-Path -Parent $MyInvocation.MyCommand.Path
$out = Join-Path $here 'app.ico'

function New-RoundRect([float]$x, [float]$y, [float]$w, [float]$h, [float]$r) {
    $d = [Math]::Min($r * 2, [Math]::Min($w, $h))
    $p = New-Object System.Drawing.Drawing2D.GraphicsPath
    $p.AddArc($x, $y, $d, $d, 180, 90)
    $p.AddArc($x + $w - $d, $y, $d, $d, 270, 90)
    $p.AddArc($x + $w - $d, $y + $h - $d, $d, $d, 0, 90)
    $p.AddArc($x, $y + $h - $d, $d, $d, 90, 90)
    $p.CloseFigure()
    return $p
}

function New-IconBitmap([int]$size) {
    $bmp = New-Object System.Drawing.Bitmap($size, $size, [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = 'AntiAlias'
    $g.PixelOffsetMode = 'HighQuality'
    $g.Clear([System.Drawing.Color]::Transparent)
    $g.ScaleTransform($size / 64.0, $size / 64.0)

    $bg   = New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::FromArgb(38, 42, 52))
    $side = New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::FromArgb(82, 204, 145))
    $mid  = New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::FromArgb(240, 242, 246))

    $g.FillPath($bg,   (New-RoundRect 1 1 62 62 15))
    $g.FillPath($side, (New-RoundRect 6 22 13 18 3))
    $g.FillPath($side, (New-RoundRect 45 22 13 18 3))
    $g.FillPath($mid,  (New-RoundRect 22 17 20 26 3))
    $g.FillRectangle($mid, 27, 46, 10, 3)

    $g.Dispose()
    return $bmp
}

# 256px 는 PNG 로 (용량이 작다)
function ConvertTo-PngBytes($bmp) {
    $ms = New-Object System.IO.MemoryStream
    $bmp.Save($ms, [System.Drawing.Imaging.ImageFormat]::Png)
    return ,$ms.ToArray()
}

# 256px 미만은 고전 BMP(DIB) 형식으로: .NET 의 Icon 클래스와 오래된 프로그램도 읽을 수 있다
#   BITMAPINFOHEADER(40바이트, 높이는 2배로 적는 규칙) + 아래에서 위로 BGRA 픽셀 + 1비트 투명 마스크(전부 0, 투명도는 알파로)
function ConvertTo-DibBytes($bmp) {
    $s = $bmp.Width
    $rect = New-Object System.Drawing.Rectangle 0, 0, $s, $s
    $data = $bmp.LockBits($rect, 'ReadOnly', [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $pixels = New-Object byte[] ($s * $s * 4)
    [System.Runtime.InteropServices.Marshal]::Copy($data.Scan0, $pixels, 0, $pixels.Length)
    $bmp.UnlockBits($data)

    $maskRow = [int]([Math]::Ceiling($s / 32.0) * 4)
    $ms = New-Object System.IO.MemoryStream
    $w = New-Object System.IO.BinaryWriter($ms)
    $w.Write([UInt32]40); $w.Write([Int32]$s); $w.Write([Int32]($s * 2))
    $w.Write([UInt16]1); $w.Write([UInt16]32); $w.Write([UInt32]0)
    $w.Write([UInt32]($s * $s * 4 + $maskRow * $s))
    $w.Write([Int32]0); $w.Write([Int32]0); $w.Write([UInt32]0); $w.Write([UInt32]0)
    for ($y = $s - 1; $y -ge 0; $y--) { $w.Write($pixels, $y * $s * 4, $s * 4) }   # 아래 줄부터
    $w.Write((New-Object byte[] ($maskRow * $s)))
    $w.Flush()
    return ,$ms.ToArray()
}

# ICO 파일: 머리(6바이트) + 크기별 목록(16바이트씩) + 크기별 그림 데이터
$sizes = 16, 20, 24, 32, 40, 48, 64, 256
$images = @()
foreach ($s in $sizes) {
    $bmp = New-IconBitmap $s
    if ($s -ge 256) { $images += ,(ConvertTo-PngBytes $bmp) } else { $images += ,(ConvertTo-DibBytes $bmp) }
    $bmp.Dispose()
}

$fs = [System.IO.File]::Create($out)
$w = New-Object System.IO.BinaryWriter($fs)
$w.Write([UInt16]0); $w.Write([UInt16]1); $w.Write([UInt16]$sizes.Count)
$offset = 6 + 16 * $sizes.Count
for ($i = 0; $i -lt $sizes.Count; $i++) {
    $s = $sizes[$i]
    $wh = if ($s -ge 256) { 0 } else { $s }     # 256 은 0 으로 적는 규칙
    $w.Write([byte]$wh); $w.Write([byte]$wh)
    $w.Write([byte]0); $w.Write([byte]0)          # 팔레트 없음, 예약
    $w.Write([UInt16]1); $w.Write([UInt16]32)     # 면 1, 32비트 색
    $w.Write([UInt32]$images[$i].Length); $w.Write([UInt32]$offset)
    $offset += $images[$i].Length
}
foreach ($img in $images) { $w.Write($img) }
$w.Close()
"아이콘 생성: $out ($($sizes -join ', ') px)"

# ---- Mac 용 app.icns: 'icns' 머리 + (종류 4글자, 길이, PNG) 묶음. 숫자는 큰 자리부터(빅 엔디언) ----
function Write-BigEndian([System.IO.BinaryWriter]$w, [uint32]$v) {
    $b = [BitConverter]::GetBytes($v); [Array]::Reverse($b); $w.Write($b)
}
$icnsOut = Join-Path $here 'app.icns'
$icnsTypes = [ordered]@{ 'ic11' = 32; 'ic12' = 64; 'ic07' = 128; 'ic13' = 256; 'ic08' = 256; 'ic14' = 512; 'ic09' = 512; 'ic10' = 1024 }
$chunks = @()
foreach ($k in $icnsTypes.Keys) {
    $bmp = New-IconBitmap $icnsTypes[$k]
    $chunks += ,@($k, (ConvertTo-PngBytes $bmp))
    $bmp.Dispose()
}
$total = 8; foreach ($c in $chunks) { $total += 8 + $c[1].Length }
$fs2 = [System.IO.File]::Create($icnsOut)
$w2 = New-Object System.IO.BinaryWriter($fs2)
$w2.Write([Text.Encoding]::ASCII.GetBytes('icns')); Write-BigEndian $w2 $total
foreach ($c in $chunks) { $w2.Write([Text.Encoding]::ASCII.GetBytes($c[0])); Write-BigEndian $w2 (8 + $c[1].Length); $w2.Write($c[1]) }
$w2.Close()
"Mac 아이콘 생성: $icnsOut"