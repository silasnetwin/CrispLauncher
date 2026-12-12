# CrispDock Plugin: Smart Image Compressor & PDF Studio
# Args: dropped image paths
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing

function Get-JpegEncoder {
    [System.Drawing.Imaging.ImageCodecInfo]::GetImageEncoders() | Where-Object { $_.MimeType -eq 'image/jpeg' } | Select-Object -First 1
}
function Save-Jpeg([System.Drawing.Image]$img, [string]$outPath, [int]$quality) {
    $enc = Get-JpegEncoder
    $ep = New-Object System.Drawing.Imaging.EncoderParameters(1)
    $ep.Param[0] = New-Object System.Drawing.Imaging.EncoderParameter([System.Drawing.Imaging.Encoder]::Quality, [long]$quality)
    $img.Save($outPath, $enc, $ep)
    $ep.Dispose()
}
function Resize-ToMax([System.Drawing.Image]$img, [int]$maxDim) {
    $w = $img.Width; $h = $img.Height
    $scale = [Math]::Min(1.0, [double]$maxDim / [Math]::Max($w,$h))
    if ($scale -ge 1.0) { return $img.Clone() }
    $nw = [int][Math]::Round($w * $scale); $nh = [int][Math]::Round($h * $scale)
    $bmp = New-Object System.Drawing.Bitmap($nw, $nh)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.InterpolationMode = [System.Drawing.Drawing2D.InterpolationMode]::HighQualityBicubic
    $g.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::HighQuality
    $g.PixelOffsetMode = [System.Drawing.Drawing2D.PixelOffsetMode]::HighQuality
    $g.CompositingQuality = [System.Drawing.Drawing2D.CompositingQuality]::HighQuality
    $g.Clear([System.Drawing.Color]::White)
    $g.DrawImage($img, 0, 0, $nw, $nh)
    $g.Dispose()
    return $bmp
}

$paths = @($args | Where-Object { $_ -and (Test-Path -LiteralPath $_) })
$imgExt = @('.png','.jpg','.jpeg','.bmp','.gif','.tif','.tiff')
$images = @($paths | Where-Object { $imgExt -contains ([IO.Path]::GetExtension($_).ToLowerInvariant()) })
if ($images.Count -eq 0) { Write-Output 'Keine unterstützten Bilddateien gefunden.'; exit 1 }

$firstDir = Split-Path -Parent $images[0]
$outDir = Join-Path $firstDir 'Compressed'
New-Item -ItemType Directory -Force -Path $outDir | Out-Null

$jpegOuts = @()
foreach ($p in $images) {
    try {
        $src = [System.Drawing.Image]::FromFile($p)
        $resized = Resize-ToMax $src 1920
        $base = [IO.Path]::GetFileNameWithoutExtension($p)
        $outPath = Join-Path $outDir ($base + '.jpg')
        Save-Jpeg $resized $outPath 82
        $jpegOuts += $outPath
        $resized.Dispose()
        $src.Dispose()
        Write-Output "Komprimiert: $outPath"
    } catch {
        Write-Output "Fehler: $p - $($_.Exception.Message)"
    }
}

if ($jpegOuts.Count -ge 1) {
    $pdfPath = Join-Path $firstDir ("Compressed_" + (Get-Date -Format 'yyyyMMdd_HHmmss') + '.pdf')
    try {
        $pdfCode = @'
using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Text;
public static class SimplePdf {
    public static void Create(string outPath, IList<string> jpegPaths) {
        using (var fs = new FileStream(outPath, FileMode.Create, FileAccess.Write)) {
            var offsets = new List<long>();
            Action<string> w = s => { var b = Encoding.ASCII.GetBytes(s); fs.Write(b,0,b.Length); };
            Func<long> pos = () => fs.Position;
            Action<int> objOff = i => { while (offsets.Count <= i) offsets.Add(0); offsets[i]=pos(); };
            w("%PDF-1.4\n%\xE2\xE3\xCF\xD3\n");
            int pageCount = jpegPaths.Count;
            int catalogId = 1; int pagesId = 2; int nextId = 3;
            var pageIds = new List<int>(); var contentIds = new List<int>(); var imageIds = new List<int>();
            for (int i=0;i<pageCount;i++){ pageIds.Add(nextId++); contentIds.Add(nextId++); imageIds.Add(nextId++); }
            objOff(catalogId); w(catalogId+" 0 obj\n<< /Type /Catalog /Pages "+pagesId+" 0 R >>\nendobj\n");
            objOff(pagesId); w(pagesId+" 0 obj\n<< /Type /Pages /Kids [");
            for(int i=0;i<pageCount;i++) w(pageIds[i]+" 0 R ");
            w("] /Count "+pageCount+" >>\nendobj\n");
            for (int i=0;i<pageCount;i++) {
                byte[] jpg = File.ReadAllBytes(jpegPaths[i]);
                int wPx, hPx; using (var img = Image.FromFile(jpegPaths[i])) { wPx = img.Width; hPx = img.Height; }
                double maxW = 595.0, maxH = 842.0;
                double scale = Math.Min(maxW / wPx, maxH / hPx);
                double dw = wPx * scale; double dh = hPx * scale;
                double ox = (maxW - dw) / 2.0; double oy = (maxH - dh) / 2.0;
                objOff(imageIds[i]);
                w(imageIds[i]+" 0 obj\n<< /Type /XObject /Subtype /Image /Width "+wPx+" /Height "+hPx+" /ColorSpace /DeviceRGB /BitsPerComponent 8 /Filter /DCTDecode /Length "+jpg.Length+" >>\nstream\n");
                fs.Write(jpg,0,jpg.Length);
                w("\nendstream\nendobj\n");
                string content = "q\n" + dw.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture) + " 0 0 " + dh.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture) + " " + ox.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture) + " " + oy.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture) + " cm\n/Im0 Do\nQ\n";
                byte[] cbytes = Encoding.ASCII.GetBytes(content);
                objOff(contentIds[i]);
                w(contentIds[i]+" 0 obj\n<< /Length "+cbytes.Length+" >>\nstream\n");
                fs.Write(cbytes,0,cbytes.Length);
                w("\nendstream\nendobj\n");
                objOff(pageIds[i]);
                w(pageIds[i]+" 0 obj\n<< /Type /Page /Parent "+pagesId+" 0 R /MediaBox [0 0 595 842] /Resources << /XObject << /Im0 "+imageIds[i]+" 0 R >> >> /Contents "+contentIds[i]+" 0 R >>\nendobj\n");
            }
            long xrefPos = pos();
            w("xref\n0 "+(offsets.Count)+"\n");
            w("0000000000 65535 f \n");
            for (int i=1;i<offsets.Count;i++) w(offsets[i].ToString("D10")+" 00000 n \n");
            w("trailer\n<< /Size "+(offsets.Count)+" /Root "+catalogId+" 0 R >>\nstartxref\n"+xrefPos+"\n%%EOF\n");
        }
    }
}
'@
        if (-not ('SimplePdf' -as [type])) { Add-Type -TypeDefinition $pdfCode -ReferencedAssemblies System.Drawing.dll }
        [SimplePdf]::Create($pdfPath, [string[]]$jpegOuts)
        Write-Output "PDF erstellt: $pdfPath"
    } catch {
        Write-Output "PDF-Erstellung fehlgeschlagen: $($_.Exception.Message)"
    }
}
Write-Output "Fertig. $($jpegOuts.Count) Bild(er) komprimiert."
