# CrispRun Plugin: Process Manager
# Arg: optional filter (process name)
param()
$ErrorActionPreference = 'SilentlyContinue'
$q = ''
if ($args.Count -gt 0) { $q = ($args -join ' ').Trim()
if ($q.ToLowerInvariant().StartsWith('kill ')) { $q = $q.Substring(5).Trim() }
elseif ($q.ToLowerInvariant() -eq 'kill') { $q = '' } }

$procs = Get-Process | Sort-Object WorkingSet64 -Descending
if (-not [string]::IsNullOrWhiteSpace($q)) {
    $procs = $procs | Where-Object { $_.ProcessName -like "*$q*" -or $_.Id.ToString() -eq $q }
}

$top = $procs | Select-Object -First 15
if (-not $top) { Write-Output 'Keine passenden Prozesse gefunden.'; exit 0 }
foreach ($p in $top) {
    $mb = [math]::Round($p.WorkingSet64 / 1MB, 1)
    $title = ''
    try { if ($p.MainWindowTitle) { $title = " - $($p.MainWindowTitle)" } } catch { }
    Write-Output ("{0,-28} {1,8} MB   PID {2}{3}" -f $p.ProcessName, $mb, $p.Id, $title)
}
