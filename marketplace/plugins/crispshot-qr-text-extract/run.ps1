# CrispShot Plugin: QR-Code & Text-Extractor (Windows OCR)
# Arg: image path
param()
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Windows.Forms

$imgPath = ''
if ($args.Count -gt 0) { $imgPath = $args[0] }
if (-not $imgPath -or -not (Test-Path -LiteralPath $imgPath)) { Write-Error 'Kein gültiger Bildpfad übergeben.'; exit 1 }
$imgPath = (Resolve-Path -LiteralPath $imgPath).Path

try {
    Add-Type -AssemblyName System.Runtime.WindowsRuntime | Out-Null
    $null = [Windows.Storage.StorageFile, Windows.Storage, ContentType=WindowsRuntime]
    $null = [Windows.Graphics.Imaging.BitmapDecoder, Windows.Graphics.Imaging, ContentType=WindowsRuntime]
    $null = [Windows.Media.Ocr.OcrEngine, Windows.Media.Ocr, ContentType=WindowsRuntime]
    $null = [Windows.Globalization.Language, Windows.Globalization, ContentType=WindowsRuntime]

    $asTaskGeneric = ([System.WindowsRuntimeSystemExtensions].GetMethods() | Where-Object { $_.Name -eq 'AsTask' -and $_.GetParameters().Count -eq 1 -and $_.GetParameters()[0].ParameterType.Name -eq 'IAsyncOperation`1' })[0]
    function Await($op, $t) { $m = $asTaskGeneric.MakeGenericMethod($t); ($m.Invoke($null, @($op))).GetAwaiter().GetResult() }

    $file = Await ([Windows.Storage.StorageFile]::GetFileFromPathAsync($imgPath)) ([Windows.Storage.StorageFile])
    $stream = Await ($file.OpenAsync([Windows.Storage.FileAccessMode]::Read)) ([Windows.Storage.Streams.IRandomAccessStream])
    $decoder = Await ([Windows.Graphics.Imaging.BitmapDecoder]::CreateAsync($stream)) ([Windows.Graphics.Imaging.BitmapDecoder])
    $bitmap = Await ($decoder.GetSoftwareBitmapAsync()) ([Windows.Graphics.Imaging.SoftwareBitmap])

    # Try user profile languages, then en-US, then any available
    $engine = $null
    try { $engine = [Windows.Media.Ocr.OcrEngine]::TryCreateFromUserProfileLanguages() } catch { $engine = $null }
    if (-not $engine) {
        try { $lang = New-Object Windows.Globalization.Language('en-US'); $engine = [Windows.Media.Ocr.OcrEngine]::TryCreateFromLanguage($lang) } catch { $engine = $null }
    }
    if (-not $engine) { throw 'Keine OCR-Sprache verfügbar. Bitte ein Windows-OCR-Sprachpaket installieren.' }

    $result = Await ($engine.RecognizeAsync($bitmap)) ([Windows.Media.Ocr.OcrResult])
    $lines = @()
    foreach ($line in $result.Lines) { $lines += $line.Text }
    $text = ($lines -join [Environment]::NewLine).Trim()

    $stream.Dispose()
    $bitmap.Dispose()

    if ([string]::IsNullOrWhiteSpace($text)) {
        Write-Output 'Kein Text erkannt.'
        exit 0
    }

    try { [System.Windows.Forms.Clipboard]::SetText($text) } catch { }
    Write-Output $text
} catch {
    $msg = $_.Exception.Message
    try { [System.Windows.Forms.Clipboard]::SetText("OCR-Fehler: $msg") } catch { }
    Write-Output "OCR-Fehler: $msg"
    exit 1
}
