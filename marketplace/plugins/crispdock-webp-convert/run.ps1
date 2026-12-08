# CrispDock Plugin: Auto WebP/PNG Converter
# Args: dropped image paths
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing

$paths = @($args | Where-Object { $_ -and (Test-Path -LiteralPath $_) })
$imgExt = @('.png','.jpg','.jpeg','.bmp','.gif','.tif','.tiff')
$images = @($paths | Where-Object { $imgExt -contains ([IO.Path]::GetExtension($_).ToLowerInvariant()) })
if ($images.Count -eq 0) { Write-Output 'Keine unterstützten Bilddateien gefunden.'; exit 1 }

function Save-Png([string]$src, [string]$dst) {
    $img = [System.Drawing.Image]::FromFile($src)
    $img.Save($dst, [System.Drawing.Imaging.ImageFormat]::Png)
    $img.Dispose()
}

function Try-Save-WebP([string]$src, [string]$dst) {
    try {
        Add-Type -AssemblyName System.Runtime.WindowsRuntime | Out-Null
        $null = [Windows.Storage.StorageFile, Windows.Storage, ContentType=WindowsRuntime]
        $null = [Windows.Graphics.Imaging.BitmapDecoder, Windows.Graphics.Imaging, ContentType=WindowsRuntime]
        $null = [Windows.Graphics.Imaging.BitmapEncoder, Windows.Graphics.Imaging, ContentType=WindowsRuntime]
        $asTaskGeneric = ([System.WindowsRuntimeSystemExtensions].GetMethods() | Where-Object { $_.Name -eq 'AsTask' -and $_.GetParameters().Count -eq 1 -and $_.GetParameters()[0].ParameterType.Name -eq 'IAsyncOperation`1' })[0]
        function Await($op, $t) { $m = $asTaskGeneric.MakeGenericMethod($t); ($m.Invoke($null, @($op))).GetAwaiter().GetResult() }

        $fileOp = [Windows.Storage.StorageFile]::GetFileFromPathAsync($src)
        $file = Await $fileOp ([Windows.Storage.StorageFile])
        $openOp = $file.OpenAsync([Windows.Storage.FileAccessMode]::Read)
        $stream = Await $openOp ([Windows.Storage.Streams.IRandomAccessStream])
        $decOp = [Windows.Graphics.Imaging.BitmapDecoder]::CreateAsync($stream)
        $decoder = Await $decOp ([Windows.Graphics.Imaging.BitmapDecoder])
        $frameOp = $decoder.GetFrameAsync(0)
        $frame = Await $frameOp ([Windows.Graphics.Imaging.BitmapFrame])
        $pixOp = $frame.GetPixelDataAsync()
        $pixelData = Await $pixOp ([Windows.Graphics.Imaging.PixelDataProvider])
        $bytes = $pixelData.DetachPixelData()
        $w = $frame.PixelWidth; $h = $frame.PixelHeight

        $folderPath = [IO.Path]::GetDirectoryName($dst)
        $name = [IO.Path]::GetFileName($dst)
        $folderOp = [Windows.Storage.StorageFolder]::GetFolderFromPathAsync($folderPath)
        $folder = Await $folderOp ([Windows.Storage.StorageFolder])
        $createOp = $folder.CreateFileAsync($name, [Windows.Storage.CreationCollisionOption]::ReplaceExisting)
        $outFile = Await $createOp ([Windows.Storage.StorageFile])
        $outOpenOp = $outFile.OpenAsync([Windows.Storage.FileAccessMode]::ReadWrite)
        $outStream = Await $outOpenOp ([Windows.Storage.Streams.IRandomAccessStream])

        $encOp = [Windows.Graphics.Imaging.BitmapEncoder]::CreateAsync([Windows.Graphics.Imaging.BitmapEncoder]::WebpEncoderId(), $outStream)
        $encoder = Await $encOp ([Windows.Graphics.Imaging.BitmapEncoder])
        $encoder.SetPixelData($frame.BitmapPixelFormat, $frame.BitmapAlphaMode, $w, $h, $frame.DpiX, $frame.DpiY, $bytes)
        $flushOp = $encoder.FlushAsync()
        ([System.WindowsRuntimeSystemExtensions].GetMethods() | Where-Object { $_.Name -eq 'AsTask' -and $_.GetParameters().Count -eq 1 -and $_.GetParameters()[0].ParameterType.Name -ne 'IAsyncOperation`1' } | Select-Object -First 1).Invoke($null,@($flushOp)).GetAwaiter().GetResult() | Out-Null
        $outStream.Dispose(); $stream.Dispose()
        return $true
    } catch {
        return $false
    }
}

foreach ($p in $images) {
    $dir = Split-Path -Parent $p
    $base = [IO.Path]::GetFileNameWithoutExtension($p)
    $webpPath = Join-Path $dir ($base + '.webp')
    # Ensure target exists as placeholder not needed; WIC create handles it
    $ok = $false
    # Try native WebP via WIC
    try {
        # Pre-create file to get path-resolvable StorageFile
        if (-not (Test-Path -LiteralPath $webpPath)) { [System.IO.File]::WriteAllBytes($webpPath, @()) }
        $ok = Try-Save-WebP $p $webpPath
    } catch { $ok = $false }

    if ($ok -and (Test-Path -LiteralPath $webpPath) -and (Get-Item -LiteralPath $webpPath).Length -gt 0) {
        Write-Output "Konvertiert (WebP): $webpPath"
    } else {
        # Fallback: optimized PNG
        try { if (Test-Path -LiteralPath $webpPath) { Remove-Item -LiteralPath $webpPath -Force -ErrorAction SilentlyContinue } } catch { }
        $pngPath = Join-Path $dir ($base + '_converted.png')
        try {
            Save-Png $p $pngPath
            Write-Output "WebP nicht verfügbar - Fallback PNG: $pngPath"
        } catch {
            Write-Output "Fehler bei $($p): $($_.Exception.Message)"
        }
    }
}
Write-Output 'Fertig.'
