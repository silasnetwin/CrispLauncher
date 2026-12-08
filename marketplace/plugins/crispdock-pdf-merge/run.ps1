# CrispDock Plugin: PDF Merger & Komprimierer
# Args: dropped file paths (PDFs/images/text files)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing

function Get-JpegEncoder { [System.Drawing.Imaging.ImageCodecInfo]::GetImageEncoders() | Where-Object { $_.MimeType -eq 'image/jpeg' } | Select-Object -First 1 }
function Save-Jpeg([System.Drawing.Image]$img, [string]$outPath, [int]$quality) {
    $enc = Get-JpegEncoder; $ep = New-Object System.Drawing.Imaging.EncoderParameters(1)
    $ep.Param[0] = New-Object System.Drawing.Imaging.EncoderParameter([System.Drawing.Imaging.Encoder]::Quality, [long]$quality)
    $img.Save($outPath, $enc, $ep); $ep.Dispose()
}

$paths = @($args | Where-Object { $_ -and (Test-Path -LiteralPath $_) })
if ($paths.Count -eq 0) { Write-Output 'Keine gültigen Dateien übergeben.'; exit 1 }

# Collect page images: render images directly; for PDFs render via Windows.Data.Pdf; for text render via GDI
$temp = Join-Path $env:TEMP ("crispsuite-pdfmerge-" + [guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Force -Path $temp | Out-Null
$pageJpgs = New-Object System.Collections.Generic.List[string]
$imgExt = @('.png','.jpg','.jpeg','.bmp','.gif','.tif','.tiff','.webp')

function Add-ImageAsPage([string]$imgPath) {
    $src = [System.Drawing.Image]::FromFile($imgPath)
    $bmp = New-Object System.Drawing.Bitmap($src.Width, $src.Height)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.Clear([System.Drawing.Color]::White)
    $g.DrawImage($src,0,0,$src.Width,$src.Height)
    $g.Dispose(); $src.Dispose()
    $out = Join-Path $temp ("page_{0:D4}.jpg" -f $script:pageIndex)
    Save-Jpeg $bmp $out 90
    $bmp.Dispose()
    $script:pageJpgs.Add($out)
    $script:pageIndex++
}

function Add-TextAsPage([string]$txtPath) {
    $text = Get-Content -LiteralPath $txtPath -Raw -ErrorAction SilentlyContinue
    if ($null -eq $text) { $text = '' }
    $bmp = New-Object System.Drawing.Bitmap(1240, 1754)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.Clear([System.Drawing.Color]::White)
    $font = New-Object System.Drawing.Font('Consolas', 11)
    $brush = [System.Drawing.Brushes]::Black
    $rect = New-Object System.Drawing.RectangleF(60,60,1120,1634)
    $g.DrawString($text, $font, $brush, $rect)
    $g.Dispose(); $font.Dispose()
    $out = Join-Path $temp ("page_{0:D4}.jpg" -f $script:pageIndex)
    Save-Jpeg $bmp $out 90
    $bmp.Dispose()
    $script:pageJpgs.Add($out)
    $script:pageIndex++
}

$script:pageIndex = 0
foreach ($p in $paths) {
    $ext = [IO.Path]::GetExtension($p).ToLowerInvariant()
    try {
        if ($imgExt -contains $ext) {
            Add-ImageAsPage $p
            Write-Output "Hinzugefügt (Bild): $([IO.Path]::GetFileName($p))"
        } elseif ($ext -eq '.pdf') {
            # Render PDF pages via Windows.Data.Pdf (WinRT)
            try {
                Add-Type -AssemblyName System.Runtime.WindowsRuntime | Out-Null
                $null = [Windows.Storage.StorageFile, Windows.Storage, ContentType=WindowsRuntime]
                $null = [Windows.Data.Pdf.PdfDocument, Windows.Data.Pdf, ContentType=WindowsRuntime]
                $asTaskGeneric = ([System.WindowsRuntimeSystemExtensions].GetMethods() | Where-Object { $_.Name -eq 'AsTask' -and $_.GetParameters().Count -eq 1 -and $_.GetParameters()[0].ParameterType.Name -eq 'IAsyncOperation`1' })[0]
                function Await-WinRt($op, $t) { $m = $asTaskGeneric.MakeGenericMethod($t); ($m.Invoke($null, @($op))).GetAwaiter().GetResult() }
                $fileOp = [Windows.Storage.StorageFile]::GetFileFromPathAsync($p)
                $storageFile = Await-WinRt $fileOp ([Windows.Storage.StorageFile])
                $pdfOp = [Windows.Data.Pdf.PdfDocument]::LoadFromFileAsync($storageFile)
                $pdfDoc = Await-WinRt $pdfOp ([Windows.Data.Pdf.PdfDocument])
                $count = $pdfDoc.PageCount
                for ($i = 0; $i -lt $count; $i++) {
                    $page = $pdfDoc.GetPage([uint32]$i)
                    $out = Join-Path $temp ("page_{0:D4}.png" -f $script:pageIndex)
                    $mem = New-Object Windows.Storage.Streams.InMemoryRandomAccessStream
                    $renderOp = $page.RenderToStreamAsync($mem)
                    ([System.WindowsRuntimeSystemExtensions].GetMethods() | Where-Object { $_.Name -eq 'AsTask' -and $_.GetParameters().Count -eq 1 -and $_.GetParameters()[0].ParameterType.Name -ne 'IAsyncOperation`1' } | Select-Object -First 1).Invoke($null,@($renderOp)).GetAwaiter().GetResult() | Out-Null
                    $mem.Seek(0) | Out-Null
                    $reader = New-Object Windows.Storage.Streams.DataReader($mem.GetInputStreamAt(0))
                    $loadOp = $reader.LoadAsync($mem.Size)
                    $loadTask = ([System.WindowsRuntimeSystemExtensions].GetMethods() | Where-Object { $_.Name -eq 'AsTask' -and $_.GetParameters().Count -eq 1 -and $_.GetParameters()[0].ParameterType.Name -eq 'IAsyncOperation`1' } | Select-Object -First 1).MakeGenericMethod([uint32]).Invoke($null,@($loadOp)); $null = $loadTask.GetAwaiter().GetResult()
                    $bytes = New-Object byte[] $mem.Size
                    $reader.ReadBytes($bytes)
                    [System.IO.File]::WriteAllBytes($out, $bytes)
                    $reader.Dispose(); $mem.Dispose(); $page.Dispose()
                    # convert png to jpg
                    $srcImg = [System.Drawing.Image]::FromFile($out)
                    $bmp = New-Object System.Drawing.Bitmap($srcImg.Width,$srcImg.Height)
                    $g=[System.Drawing.Graphics]::FromImage($bmp); $g.Clear([System.Drawing.Color]::White); $g.DrawImage($srcImg,0,0,$srcImg.Width,$srcImg.Height); $g.Dispose(); $srcImg.Dispose()
                    $jpgOut = [IO.Path]::ChangeExtension($out,'.jpg')
                    Save-Jpeg $bmp $jpgOut 90
                    $bmp.Dispose(); Remove-Item -LiteralPath $out -Force -ErrorAction SilentlyContinue
                    $script:pageJpgs.Add($jpgOut)
                    $script:pageIndex++
                }
                $pdfDoc.Dispose()
                Write-Output "Hinzugefügt (PDF): $([IO.Path]::GetFileName($p)) ($count Seite(n))"
            } catch {
                Write-Output "PDF konnte nicht gerendert werden ($([IO.Path]::GetFileName($p))): $($_.Exception.Message) - als Hinweis übersprungen."
            }
        } elseif ($ext -in @('.txt','.md','.log','.csv','.json','.xml','.ps1','.cs','.js','.ts','.html','.css')) {
            Add-TextAsPage $p
            Write-Output "Hinzugefügt (Text): $([IO.Path]::GetFileName($p))"
        } else {
            # try as image
            try { Add-ImageAsPage $p; Write-Output "Hinzugefügt: $([IO.Path]::GetFileName($p))" }
            catch { Write-Output "Übersprungen (nicht unterstützt): $([IO.Path]::GetFileName($p))" }
        }
    } catch {
        Write-Output "Fehler bei $([IO.Path]::GetFileName($p)): $($_.Exception.Message)"
    }
}

if ($pageJpgs.Count -eq 0) { Write-Output 'Keine verwertbaren Seiten gefunden.'; exit 1 }

$firstDir = Split-Path -Parent $paths[0]
$outPdf = Join-Path $firstDir ("Merged_" + (Get-Date -Format 'yyyyMMdd_HHmmss') + '.pdf')

$pdfCode = @'
using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Text;
public static class SimplePdfMerge {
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
if (-not ('SimplePdfMerge' -as [type])) { Add-Type -TypeDefinition $pdfCode -ReferencedAssemblies System.Drawing.dll }
[SimplePdfMerge]::Create($outPdf, $pageJpgs.ToArray())

# cleanup temp
try { Remove-Item -LiteralPath $temp -Recurse -Force -ErrorAction SilentlyContinue } catch { }

# open/select in explorer
try { Start-Process explorer.exe "/select,`"$outPdf`"" } catch { }

Write-Output "PDF erstellt: $outPdf"
Write-Output "Seiten: $($pageJpgs.Count)"
