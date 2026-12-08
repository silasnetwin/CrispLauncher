# CrispRun Plugin: System Cleanup & DNS Flush
# Arg: optional mode (dns | trash | temp | clean/all)
param()
$ErrorActionPreference = 'SilentlyContinue'
$q = ''
if ($args.Count -gt 0) { $q = ($args -join ' ').Trim()
if ($q.ToLowerInvariant().StartsWith('clean ')) { $q = $q.Substring(6).Trim() }
elseif ($q.ToLowerInvariant() -eq 'clean') { $q = 'clean' }
$q = $q.ToLowerInvariant() }

$did = $false

if ($q -eq '' -or $q -eq 'clean' -or $q -eq 'all' -or $q -eq 'temp') {
    $temp = $env:TEMP
    $cutoff = (Get-Date).AddHours(-24)
    $freed = 0L
    $deleted = 0
    $skipped = 0
    Get-ChildItem -LiteralPath $temp -Force -ErrorAction SilentlyContinue | ForEach-Object {
        try {
            $tooOld = $_.LastWriteTime -lt $cutoff
            if (-not $tooOld) { return }
            $size = 0L
            if (-not $_.PSIsContainer) { $size = $_.Length } else { $size = (Get-ChildItem -LiteralPath $_.FullName -Recurse -Force -ErrorAction SilentlyContinue | Measure-Object -Property Length -Sum -ErrorAction SilentlyContinue).Sum; if (-not $size) { $size = 0 } }
            Remove-Item -LiteralPath $_.FullName -Recurse -Force -ErrorAction Stop
            $freed += [int64]$size
            $deleted++
        } catch { $skipped++ }
    }
    $mb = [math]::Round($freed / 1MB, 2)
    Write-Output "Temp bereinigt: $deleted Element(e) gelöscht, $skipped übersprungen, ~$mb MB freigegeben."
    $did = $true
}

if ($q -eq '' -or $q -eq 'clean' -or $q -eq 'all' -or $q -eq 'trash') {
    try {
        Clear-RecycleBin -Force -ErrorAction SilentlyContinue
        Write-Output 'Papierkorb: geleert (oder war bereits leer).'
    } catch {
        Write-Output "Papierkorb: konnte nicht vollständig geleert werden ($($_.Exception.Message))."
    }
    $did = $true
}

if ($q -eq 'dns') {
    try {
        ipconfig /flushdns | Out-Null
        Write-Output 'DNS-Cache: geleert (ipconfig /flushdns).'
    } catch {
        Write-Output "DNS-Flush fehlgeschlagen: $($_.Exception.Message)"
    }
    $did = $true
}

if (-not $did) {
    Write-Output "Unbekannte Aktion '$q'. Unterstützt: clean, temp, trash, dns, all."
}
