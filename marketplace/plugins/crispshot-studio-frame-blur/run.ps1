# CrispShot Plugin: Studio Frame & Privacy Blur
# Arg: image path
param()
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing

$imgPath = ''
if ($args.Count -gt 0) { $imgPath = $args[0] }
if (-not $imgPath -or -not (Test-Path -LiteralPath $imgPath)) { Write-Error 'Kein gültiger Bildpfad übergeben.'; exit 1 }

$src = [System.Drawing.Image]::FromFile($imgPath)
$srcW = $src.Width; $srcH = $src.Height

$padding = 72
$outer = 48
$radius = 18
$shadow = 28
$canvasW = $srcW + ($padding * 2) + ($outer * 2)
$canvasH = $srcH + ($padding * 2) + ($outer * 2)

$bmp = New-Object System.Drawing.Bitmap($canvasW, $canvasH)
$g = [System.Drawing.Graphics]::FromImage($bmp)
$g.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::AntiAlias
$g.InterpolationMode = [System.Drawing.Drawing2D.InterpolationMode]::HighQualityBicubic
$g.PixelOffsetMode = [System.Drawing.Drawing2D.PixelOffsetMode]::HighQuality

# Studio background (soft diagonal gradient)
$bgRect = New-Object System.Drawing.Rectangle(0,0,$canvasW,$canvasH)
$bg = New-Object System.Drawing.Drawing2D.LinearGradientBrush($bgRect, [System.Drawing.Color]::FromArgb(255,244,246,250), [System.Drawing.Color]::FromArgb(255,214,220,232), 45.0)
$g.FillRectangle($bg, $bgRect)
$bg.Dispose()

# subtle decorative circles
$c1 = New-Object System.Drawing.SolidBrush([System.Drawing.Color]::FromArgb(18,80,120,255))
$g.FillEllipse($c1, -80, -80, 320, 320)
$c1.Dispose()
$c2 = New-Object System.Drawing.SolidBrush([System.Drawing.Color]::FromArgb(14,255,140,100))
$g.FillEllipse($c2, $canvasW-260, $canvasH-260, 340, 340)
$c2.Dispose()

# shadow
$cardX = $outer; $cardY = $outer; $cardW = $srcW + ($padding*2); $cardH = $srcH + ($padding*2)
for ($i = $shadow; $i -gt 0; $i--) {
    $alpha = [int](14 * (1.0 - ($i / $shadow)))
    $pen = New-Object System.Drawing.Pen([System.Drawing.Color]::FromArgb($alpha, 20,24,40), 1)
    $rect = New-Object System.Drawing.Rectangle(($cardX - $i), ($cardY - $i + 3), ($cardW + $i*2), ($cardH + $i*2))
    $path = New-Object System.Drawing.Drawing2D.GraphicsPath
    $d = ($radius + $i) * 2
    $path.AddArc($rect.X, $rect.Y, $d, $d, 180, 90)
    $path.AddArc($rect.Right-$d, $rect.Y, $d, $d, 270, 90)
    $path.AddArc($rect.Right-$d, $rect.Bottom-$d, $d, $d, 0, 90)
    $path.AddArc($rect.X, $rect.Bottom-$d, $d, $d, 90, 90)
    $path.CloseFigure()
    $g.DrawPath($pen, $path)
    $pen.Dispose(); $path.Dispose()
}

# card
$cardRect = New-Object System.Drawing.Rectangle($cardX,$cardY,$cardW,$cardH)
$cardPath = New-Object System.Drawing.Drawing2D.GraphicsPath
$d2 = $radius*2
$cardPath.AddArc($cardRect.X, $cardRect.Y, $d2, $d2, 180, 90)
$cardPath.AddArc($cardRect.Right-$d2, $cardRect.Y, $d2, $d2, 270, 90)
$cardPath.AddArc($cardRect.Right-$d2, $cardRect.Bottom-$d2, $d2, $d2, 0, 90)
$cardPath.AddArc($cardRect.X, $cardRect.Bottom-$d2, $d2, $d2, 90, 90)
$cardPath.CloseFigure()
$cardBrush = New-Object System.Drawing.SolidBrush([System.Drawing.Color]::FromArgb(255,255,255,255))
$g.FillPath($cardBrush, $cardPath)
$cardBrush.Dispose()
$borderPen = New-Object System.Drawing.Pen([System.Drawing.Color]::FromArgb(40,30,40,60), 1)
$g.DrawPath($borderPen, $cardPath)
$borderPen.Dispose()

# image with rounded corners
$imgX = $cardX + $padding
$imgY = $cardY + $padding
$imgRect = New-Object System.Drawing.Rectangle($imgX,$imgY,$srcW,$srcH)
$inner = 12
$imgClip = New-Object System.Drawing.Drawing2D.GraphicsPath
$d3 = $inner*2
$imgClip.AddArc($imgRect.X, $imgRect.Y, $d3, $d3, 180, 90)
$imgClip.AddArc($imgRect.Right-$d3, $imgRect.Y, $d3, $d3, 270, 90)
$imgClip.AddArc($imgRect.Right-$d3, $imgRect.Bottom-$d3, $d3, $d3, 0, 90)
$imgClip.AddArc($imgRect.X, $imgRect.Bottom-$d3, $d3, $d3, 90, 90)
$imgClip.CloseFigure()
$g.SetClip($imgClip)
$g.DrawImage($src, $imgRect)
$g.ResetClip()
$imgPen = New-Object System.Drawing.Pen([System.Drawing.Color]::FromArgb(35,0,0,0), 1)
$g.DrawPath($imgPen, $imgClip)
$imgPen.Dispose(); $imgClip.Dispose()
$cardPath.Dispose()
$src.Dispose()

$outDir = Join-Path ([Environment]::GetFolderPath('MyPictures')) 'CrispShot'
New-Item -ItemType Directory -Force -Path $outDir | Out-Null
$outPath = Join-Path $outDir ("studio-frame_" + (Get-Date -Format 'yyyyMMdd_HHmmss') + ".png")
$bmp.Save($outPath, [System.Drawing.Imaging.ImageFormat]::Png)
$g.Dispose(); $bmp.Dispose()

Write-Output $outPath
