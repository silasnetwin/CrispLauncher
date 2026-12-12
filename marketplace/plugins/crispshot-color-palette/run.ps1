# CrispShot Plugin: Screenshot-Farbpalette extrahieren
# Arg: image path
param()
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing
Add-Type -AssemblyName System.Windows.Forms

$imgPath = ''
if ($args.Count -gt 0) { $imgPath = $args[0] }
if (-not $imgPath -or -not (Test-Path -LiteralPath $imgPath)) {
    Write-Error 'Kein gültiger Bildpfad übergeben.'
    exit 1
}

$src = [System.Drawing.Bitmap]::FromFile($imgPath)
try {
    $thumb = New-Object System.Drawing.Bitmap(100, 100)
    $g = [System.Drawing.Graphics]::FromImage($thumb)
    $g.InterpolationMode = [System.Drawing.Drawing2D.InterpolationMode]::HighQualityBilinear
    $g.DrawImage($src, 0, 0, 100, 100)
    $g.Dispose()

    $counts = @{}
    for ($y = 0; $y -lt $thumb.Height; $y++) {
        for ($x = 0; $x -lt $thumb.Width; $x++) {
            $px = $thumb.GetPixel($x, $y)
            if ($px.A -lt 32) { continue }
            # Quantize to 4-bit buckets per channel
            $rq = ($px.R -band 0xF0)
            $gq = ($px.G -band 0xF0)
            $bq = ($px.B -band 0xF0)
            $key = '{0:X2}{1:X2}{2:X2}' -f $rq, $gq, $bq
            if ($counts.ContainsKey($key)) { $counts[$key]++ } else { $counts[$key] = 1 }
        }
    }

    $top = $counts.GetEnumerator() | Sort-Object -Property Value -Descending | Select-Object -First 5
    $hexes = @()
    foreach ($entry in $top) {
        $hexes += ('#' + $entry.Key.ToUpperInvariant())
    }

    if ($hexes.Count -eq 0) {
        Write-Output 'Keine Farben gefunden.'
        exit 0
    }

    $result = $hexes -join ', '
    try { [System.Windows.Forms.Clipboard]::SetText($result) } catch { }
    Write-Output $result
} finally {
    if ($thumb) { $thumb.Dispose() }
    $src.Dispose()
}
