# CrispShot Plugin: macOS Window Frame Wrapper
# Arg: image path
param()
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing

$imgPath = ''
if ($args.Count -gt 0) { $imgPath = $args[0] }
if (-not $imgPath -or -not (Test-Path -LiteralPath $imgPath)) { Write-Error 'Kein gültiger Bildpfad übergeben.'; exit 1 }

$src = [System.Drawing.Image]::FromFile($imgPath)
$srcW = $src.Width; $srcH = $src.Height

$padding = 56
$titleH = 44
$radius = 14
$outerPad = 40
$shadow = 24

$canvasW = $srcW + ($padding * 2) + ($outerPad * 2)
$canvasH = $srcH + $titleH + ($padding * 2) + ($outerPad * 2)

$bmp = New-Object System.Drawing.Bitmap($canvasW, $canvasH)
$g = [System.Drawing.Graphics]::FromImage($bmp)
$g.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::AntiAlias
$g.InterpolationMode = [System.Drawing.Drawing2D.InterpolationMode]::HighQualityBicubic
$g.PixelOffsetMode = [System.Drawing.Drawing2D.PixelOffsetMode]::HighQuality
$g.Clear([System.Drawing.Color]::FromArgb(0,0,0,0))

# Background gradient
$bgRect = New-Object System.Drawing.Rectangle(0,0,$canvasW,$canvasH)
$bgBrush = New-Object System.Drawing.Drawing2D.LinearGradientBrush($bgRect, [System.Drawing.Color]::FromArgb(255,30,31,41), [System.Drawing.Color]::FromArgb(255,15,17,24), 45.0)
$g.FillRectangle($bgBrush, $bgRect)
$bgBrush.Dispose()

# Shadow
$cardX = $outerPad; $cardY = $outerPad; $cardW = $srcW + ($padding*2); $cardH = $srcH + $titleH + ($padding*2)
for ($i = $shadow; $i -gt 0; $i--) {
    $alpha = [int](18 * (1.0 - ($i / $shadow)))
    $pen = New-Object System.Drawing.Pen([System.Drawing.Color]::FromArgb($alpha, 0,0,0), 1)
    $r = $radius + $i
    $rect = New-Object System.Drawing.Rectangle(($cardX - $i), ($cardY - $i + 2), ($cardW + $i*2), ($cardH + $i*2))
    $path = New-Object System.Drawing.Drawing2D.GraphicsPath
    $d = $r*2
    $path.AddArc($rect.X, $rect.Y, $d, $d, 180, 90)
    $path.AddArc($rect.Right-$d, $rect.Y, $d, $d, 270, 90)
    $path.AddArc($rect.Right-$d, $rect.Bottom-$d, $d, $d, 0, 90)
    $path.AddArc($rect.X, $rect.Bottom-$d, $d, $d, 90, 90)
    $path.CloseFigure()
    $g.DrawPath($pen, $path)
    $pen.Dispose(); $path.Dispose()
}

# Card background (rounded)
$cardRect = New-Object System.Drawing.Rectangle($cardX, $cardY, $cardW, $cardH)
$cardPath = New-Object System.Drawing.Drawing2D.GraphicsPath
$d2 = $radius*2
$cardPath.AddArc($cardRect.X, $cardRect.Y, $d2, $d2, 180, 90)
$cardPath.AddArc($cardRect.Right-$d2, $cardRect.Y, $d2, $d2, 270, 90)
$cardPath.AddArc($cardRect.Right-$d2, $cardRect.Bottom-$d2, $d2, $d2, 0, 90)
$cardPath.AddArc($cardRect.X, $cardRect.Bottom-$d2, $d2, $d2, 90, 90)
$cardPath.CloseFigure()
$cardBrush = New-Object System.Drawing.SolidBrush([System.Drawing.Color]::FromArgb(255, 45, 46, 56))
$g.FillPath($cardBrush, $cardPath)
$cardBrush.Dispose()

# Title bar
$titleRect = New-Object System.Drawing.Rectangle($cardX, $cardY, $cardW, $titleH)
$titleBrush = New-Object System.Drawing.Drawing2D.LinearGradientBrush($titleRect, [System.Drawing.Color]::FromArgb(255,62,63,74), [System.Drawing.Color]::FromArgb(255,48,49,58), 90.0)
# clip to top rounded
$g.SetClip($cardPath)
$g.FillRectangle($titleBrush, $titleRect)
$g.ResetClip()
$titleBrush.Dispose()

# Border
$borderPen = New-Object System.Drawing.Pen([System.Drawing.Color]::FromArgb(90,255,255,255), 1)
$g.DrawPath($borderPen, $cardPath)
$borderPen.Dispose()

# Window dots
$dotY = $cardY + [int]($titleH/2) - 6
$dotX = $cardX + 18
$colors = @(
    [System.Drawing.Color]::FromArgb(255,255,95,87),
    [System.Drawing.Color]::FromArgb(255,254,188,46),
    [System.Drawing.Color]::FromArgb(255,39,201,63)
)
foreach ($c in $colors) {
    $b = New-Object System.Drawing.SolidBrush($c)
    $g.FillEllipse($b, $dotX, $dotY, 12, 12)
    $b.Dispose()
    $dotX += 20
}

# Title text
$title = [IO.Path]::GetFileNameWithoutExtension($imgPath)
$font = New-Object System.Drawing.Font('Segoe UI', 10, [System.Drawing.FontStyle]::Regular)
$sf = New-Object System.Drawing.StringFormat
$sf.Alignment = [System.Drawing.StringAlignment]::Center
$sf.LineAlignment = [System.Drawing.StringAlignment]::Center
$textRect = New-Object System.Drawing.RectangleF($cardX, $cardY, $cardW, $titleH)
$textBrush = New-Object System.Drawing.SolidBrush([System.Drawing.Color]::FromArgb(180,240,240,240))
$g.DrawString($title, $font, $textBrush, $textRect, $sf)
$textBrush.Dispose(); $font.Dispose(); $sf.Dispose()

# Screenshot (rounded inner clip)
$imgX = $cardX + $padding
$imgY = $cardY + $titleH + $padding
$imgRect = New-Object System.Drawing.Rectangle($imgX, $imgY, $srcW, $srcH)
$innerRadius = 8
$imgPath2 = New-Object System.Drawing.Drawing2D.GraphicsPath
$d3 = $innerRadius*2
$imgPath2.AddArc($imgRect.X, $imgRect.Y, $d3, $d3, 180, 90)
$imgPath2.AddArc($imgRect.Right-$d3, $imgRect.Y, $d3, $d3, 270, 90)
$imgPath2.AddArc($imgRect.Right-$d3, $imgRect.Bottom-$d3, $d3, $d3, 0, 90)
$imgPath2.AddArc($imgRect.X, $imgRect.Bottom-$d3, $d3, $d3, 90, 90)
$imgPath2.CloseFigure()
$g.SetClip($imgPath2)
$g.DrawImage($src, $imgRect)
$g.ResetClip()
$imgBorder = New-Object System.Drawing.Pen([System.Drawing.Color]::FromArgb(50,0,0,0), 1)
$g.DrawPath($imgBorder, $imgPath2)
$imgBorder.Dispose()
$imgPath2.Dispose()
$cardPath.Dispose()
$src.Dispose()

$outDir = Join-Path ([Environment]::GetFolderPath('MyPictures')) 'CrispShot'
New-Item -ItemType Directory -Force -Path $outDir | Out-Null
$outPath = Join-Path $outDir ("macos-frame_" + (Get-Date -Format 'yyyyMMdd_HHmmss') + ".png")
$bmp.Save($outPath, [System.Drawing.Imaging.ImageFormat]::Png)
$g.Dispose(); $bmp.Dispose()

Write-Output $outPath
