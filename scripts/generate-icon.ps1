$ErrorActionPreference = 'Stop'

Add-Type -AssemblyName System.Drawing

$repo = Split-Path $PSScriptRoot -Parent
$outDir = Join-Path $repo 'src\EQLTracker.App\Assets'
New-Item -ItemType Directory -Path $outDir -Force | Out-Null
$icoPath = Join-Path $outDir 'EQLTracker.ico'

function New-RadarPngBytes([int]$size) {
    $bmp = New-Object System.Drawing.Bitmap $size, $size
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::AntiAlias
    $g.Clear([System.Drawing.Color]::Transparent)

    $pad = [Math]::Max(1.0, $size * 0.05)
    $d = $size - 2 * $pad

    $bgBrush = New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::FromArgb(248, 19, 23, 32))
    $g.FillEllipse($bgBrush, [float]$pad, [float]$pad, [float]$d, [float]$d)

    $gold = [System.Drawing.Color]::FromArgb(255, 240, 184, 73)
    $ringPen = New-Object System.Drawing.Pen $gold, ([float][Math]::Max(1.5, $size * 0.07))
    $g.DrawEllipse($ringPen, [float]($pad + $d * 0.08), [float]($pad + $d * 0.08), [float]($d * 0.84), [float]($d * 0.84))

    $innerPen = New-Object System.Drawing.Pen ([System.Drawing.Color]::FromArgb(145, 240, 184, 73)), ([float][Math]::Max(1.0, $size * 0.045))
    $g.DrawEllipse($innerPen, [float]($pad + $d * 0.27), [float]($pad + $d * 0.27), [float]($d * 0.46), [float]($d * 0.46))

    $sweepPen = New-Object System.Drawing.Pen $gold, ([float][Math]::Max(1.5, $size * 0.065))
    $sweepPen.StartCap = [System.Drawing.Drawing2D.LineCap]::Round
    $sweepPen.EndCap = [System.Drawing.Drawing2D.LineCap]::Round
    $cx = $size / 2.0
    $g.DrawLine($sweepPen, [float]$cx, [float]$cx, [float]($cx + $d * 0.28), [float]($cx - $d * 0.28))

    $dotBrush = New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::FromArgb(255, 52, 211, 153))
    $dotR = [Math]::Max(1.5, $size * 0.09)
    $g.FillEllipse($dotBrush, [float]($cx - $dotR), [float]($cx - $dotR), [float]($dotR * 2), [float]($dotR * 2))

    $ms = New-Object System.IO.MemoryStream
    $bmp.Save($ms, [System.Drawing.Imaging.ImageFormat]::Png)
    $bytes = $ms.ToArray()

    $ms.Dispose()
    $dotBrush.Dispose()
    $sweepPen.Dispose()
    $innerPen.Dispose()
    $ringPen.Dispose()
    $bgBrush.Dispose()
    $g.Dispose()
    $bmp.Dispose()
    return ,$bytes
}

$sizes = @(16, 32, 48, 256)
$frames = @()
foreach ($s in $sizes) {
    $frames += ,@($s, (New-RadarPngBytes $s))
}

$fs = [System.IO.File]::Create($icoPath)
$bw = New-Object System.IO.BinaryWriter $fs
# ICONDIR header
$bw.Write([uint16]0)
$bw.Write([uint16]1)
$bw.Write([uint16]$frames.Count)

$offset = 6 + 16 * $frames.Count
foreach ($f in $frames) {
    $sz = $f[0]
    $data = $f[1]
    $wByte = if ($sz -ge 256) { [byte]0 } else { [byte]$sz }
    $bw.Write($wByte)
    $bw.Write($wByte)
    $bw.Write([byte]0)
    $bw.Write([byte]0)
    $bw.Write([uint16]1)
    $bw.Write([uint16]32)
    $bw.Write([uint32]$data.Length)
    $bw.Write([uint32]$offset)
    $offset += $data.Length
}
foreach ($f in $frames) {
    $bw.Write([byte[]]$f[1])
}
$bw.Dispose()
$fs.Dispose()
Write-Host "Generated $icoPath ($((Get-Item $icoPath).Length) bytes)"
