# CrispDock Plugin: Instant Base64 & Hash Tool
# Args: one or more dropped file paths
$ErrorActionPreference = 'Stop'
$files = @($args | Where-Object { $_ -and (Test-Path -LiteralPath $_) })
if ($files.Count -eq 0) { Write-Output 'Kein gültiger Dateipfad übergeben.'; exit 1 }

Add-Type -AssemblyName System.Windows.Forms | Out-Null
$lines = @()
foreach ($path in $files) {
    try {
        $item = Get-Item -LiteralPath $path -ErrorAction Stop
        $bytes = [System.IO.File]::ReadAllBytes($item.FullName)
        $sha = [System.BitConverter]::ToString([System.Security.Cryptography.SHA256]::Create().ComputeHash($bytes)).Replace('-', '').ToLowerInvariant()
        $sizeKb = [math]::Round($item.Length / 1KB, 2)
        $lines += "Datei: $($item.Name)"
        $lines += "Größe: $sizeKb KB"
        $lines += "SHA256: $sha"
        if ($item.Length -le 5MB) {
            $b64 = [Convert]::ToBase64String($bytes)
            $lines += "Base64 (Länge): $($b64.Length) Zeichen"
            $lines += "Base64: $b64"
        } else {
            $lines += 'Base64: übersprungen (Datei > 5 MB)'
        }
        $lines += '---'
    } catch {
        $lines += "Fehler bei $path : $($_.Exception.Message)"
        $lines += '---'
    }
}
$result = ($lines -join [Environment]::NewLine).TrimEnd('-', " ", "`r", "`n")
try { [System.Windows.Forms.Clipboard]::SetText($result) } catch { }
Write-Output $result
