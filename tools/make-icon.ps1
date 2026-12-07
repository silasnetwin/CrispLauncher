param()

$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing

function New-RoundedRectPath([System.Drawing.RectangleF]$rect, [float]$radius) {
    $path = New-Object System.Drawing.Drawing2D.GraphicsPath
    $d = $radius * 2
    $path.AddArc($rect.X, $rect.Y, $d, $d, 180, 90)
    $path.AddArc($rect.Right - $d, $rect.Y, $d, $d, 270, 90)
    $path.AddArc($rect.Right - $d, $rect.Bottom - $d, $d, $d, 0, 90)
    $path.AddArc($rect.X, $rect.Bottom - $d, $d, $d, 90, 90)
    $path.CloseFigure()
    return $path
}

function Draw-Icon([int]$size) {
    $bmp = New-Object System.Drawing.Bitmap($size, $size)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::AntiAlias
    $g.InterpolationMode = [System.Drawing.Drawing2D.InterpolationMode]::HighQualityBicubic
    $g.PixelOffsetMode = [System.Drawing.Drawing2D.PixelOffsetMode]::HighQuality
    $g.Clear([System.Drawing.Color]::Transparent)

    $pad = [float]($size * 0.06)
    $rect = New-Object System.Drawing.RectangleF($pad, $pad, ($size - 2*$pad), ($size - 2*$pad))
    $radius = [float]($size * 0.22)
    $bgPath = New-RoundedRectPath $rect $radius

    $bgBrush = New-Object System.Drawing.Drawing2D.LinearGradientBrush(
        $rect,
        [System.Drawing.Color]::FromArgb(255, 15, 39, 64),
        [System.Drawing.Color]::FromArgb(255, 6, 18, 31),
        45.0)
    $g.FillPath($bgBrush, $bgPath)

    $borderPen = New-Object System.Drawing.Pen([System.Drawing.Color]::FromArgb(90, 76, 201, 240), [float]([Math]::Max(1, $size * 0.01)))
    $g.DrawPath($borderPen, $bgPath)

    $glowRect = New-Object System.Drawing.RectangleF(($rect.X + $size*0.08), ($rect.Y + $size*0.05), ($rect.Width - $size*0.16), ($rect.Height*0.45))
    $glowPath = New-RoundedRectPath $glowRect ([float]($size*0.12))
    $glowBrush = New-Object System.Drawing.Drawing2D.LinearGradientBrush(
        $glowRect,
        [System.Drawing.Color]::FromArgb(55, 76, 201, 240),
        [System.Drawing.Color]::FromArgb(0, 76, 201, 240),
        90.0)
    $g.FillPath($glowBrush, $glowPath)

    $gridLeft = $rect.X + $rect.Width * 0.20
    $gridTop = $rect.Y + $rect.Height * 0.20
    $gridW = $rect.Width * 0.60
    $gridH = $rect.Height * 0.60
    $gap = $gridW * 0.08
    $tileW = ($gridW - $gap) / 2
    $tileH = ($gridH - $gap) / 2
    $tileR = [float]($tileW * 0.22)

    $colors = @(
        [System.Drawing.Color]::FromArgb(230, 30, 111, 163),
        [System.Drawing.Color]::FromArgb(235, 45, 168, 255),
        [System.Drawing.Color]::FromArgb(220, 22, 63, 92),
        [System.Drawing.Color]::FromArgb(240, 76, 201, 240)
    )
    $positions = @(@(0,0), @(1,0), @(0,1), @(1,1))

    for ($i = 0; $i -lt 4; $i++) {
        $col = $positions[$i][0]
        $row = $positions[$i][1]
        $tx = $gridLeft + $col * ($tileW + $gap)
        $ty = $gridTop + $row * ($tileH + $gap)
        $tileRect = New-Object System.Drawing.RectangleF($tx, $ty, $tileW, $tileH)
        $tilePath = New-RoundedRectPath $tileRect $tileR
        $tileBrush = New-Object System.Drawing.SolidBrush($colors[$i])
        $g.FillPath($tileBrush, $tilePath)
        $tileBrush.Dispose()
        $tilePath.Dispose()
    }

    $cx = $rect.X + $rect.Width / 2
    $cy = $rect.Y + $rect.Height / 2
    $tri = [float]($size * 0.11)
    $offset = [float]($size * 0.012)
    $p1 = New-Object System.Drawing.PointF(($cx - $tri*0.55 + $offset), ($cy - $tri))
    $p2 = New-Object System.Drawing.PointF(($cx - $tri*0.55 + $offset), ($cy + $tri))
    $p3 = New-Object System.Drawing.PointF(($cx + $tri*0.85 + $offset), $cy)
    $shadowBrush = New-Object System.Drawing.SolidBrush([System.Drawing.Color]::FromArgb(60, 0, 0, 0))
    $g.FillPolygon($shadowBrush, [System.Drawing.PointF[]]@(
        (New-Object System.Drawing.PointF(($p1.X+1), ($p1.Y+1))),
        (New-Object System.Drawing.PointF(($p2.X+1), ($p2.Y+1))),
        (New-Object System.Drawing.PointF(($p3.X+1), ($p3.Y+1)))
    ))
    $shadowBrush.Dispose()
    $white = New-Object System.Drawing.SolidBrush([System.Drawing.Color]::FromArgb(245, 255, 255, 255))
    $g.FillPolygon($white, [System.Drawing.PointF[]]@($p1,$p2,$p3))
    $white.Dispose()

    $g.Dispose()
    return $bmp
}

function Save-Png([System.Drawing.Bitmap]$bmp, [string]$path) {
    $dir = Split-Path $path -Parent
    if (-not (Test-Path $dir)) { New-Item -ItemType Directory -Force -Path $dir | Out-Null }
    $bmp.Save($path, [System.Drawing.Imaging.ImageFormat]::Png)
}

function Write-Ico([int[]]$sizes, [string]$icoPath) {
    $pngBytesList = @()
    foreach ($s in $sizes) {
        $bmp = Draw-Icon $s
        $ms = New-Object System.IO.MemoryStream
        $bmp.Save($ms, [System.Drawing.Imaging.ImageFormat]::Png)
        $pngBytesList += ,($ms.ToArray())
        $ms.Dispose()
        $bmp.Dispose()
    }

    $stream = New-Object System.IO.FileStream($icoPath, [System.IO.FileMode]::Create, [System.IO.FileAccess]::Write)
    $bw = New-Object System.IO.BinaryWriter($stream)
    $count = $sizes.Count
    $bw.Write([UInt16]0)
    $bw.Write([UInt16]1)
    $bw.Write([UInt16]$count)

    $offset = 6 + (16 * $count)
    for ($i = 0; $i -lt $count; $i++) {
        $s = $sizes[$i]
        $data = [byte[]]$pngBytesList[$i]
        $wByte = if ($s -ge 256) { [byte]0 } else { [byte]$s }
        $hByte = if ($s -ge 256) { [byte]0 } else { [byte]$s }
        $bw.Write($wByte)
        $bw.Write($hByte)
        $bw.Write([byte]0)
        $bw.Write([byte]0)
        $bw.Write([UInt16]1)
        $bw.Write([UInt16]32)
        $bw.Write([UInt32]$data.Length)
        $bw.Write([UInt32]$offset)
        $offset += $data.Length
    }

    for ($i = 0; $i -lt $count; $i++) {
        $bw.Write([byte[]]$pngBytesList[$i])
    }

    $bw.Flush()
    $bw.Dispose()
    $stream.Dispose()
}

$root = Split-Path $PSScriptRoot -Parent
$iconDir = Join-Path $root 'assets\icon'
New-Item -ItemType Directory -Force -Path $iconDir | Out-Null

$master = Draw-Icon 512
Save-Png $master (Join-Path $iconDir 'AppIcon.png')
$master.Dispose()

$png256 = Draw-Icon 256
Save-Png $png256 (Join-Path $iconDir 'AppIcon-256.png')
$png256.Dispose()

$sizes = @(16,32,48,64,256)
Write-Ico $sizes (Join-Path $root 'app.ico')
Write-Ico $sizes (Join-Path $iconDir 'app.ico')

Write-Host 'Icon generated.'
