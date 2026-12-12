# CrispRun Plugin: Port Killer & Dev Tools
# Arg: <port> | <port> kill | <filter>
param()
$ErrorActionPreference = 'SilentlyContinue'
$q = ''
if ($args.Count -gt 0) { $q = ($args -join ' ').Trim()
if ($q.ToLowerInvariant().StartsWith('port ')) { $q = $q.Substring(5).Trim() } }

$parts = @($q -split '\s+' | Where-Object { $_ })
$port = $null
$wantsKill = $false
foreach ($p in $parts) { if ($p -match '^\d+$') { $port = [int]$p } if ($p -ieq 'kill' -or $p -ieq 'stop') { $wantsKill = $true } }

if ($port -and $wantsKill) {
    $conns = Get-NetTCPConnection -LocalPort $port -State Listen -ErrorAction SilentlyContinue
    $pids = @($conns | Select-Object -ExpandProperty OwningProcess -Unique)
    if ($pids.Count -eq 0) { Write-Output "Kein lauschender Prozess auf Port $port gefunden."; exit 0 }
    foreach ($procId in $pids) {
        try {
            $name = (Get-Process -Id $procId -ErrorAction SilentlyContinue).ProcessName
            Stop-Process -Id $procId -Force -ErrorAction Stop
            Write-Output "Beendet: PID $procId ($name) auf Port $port"
        } catch {
            Write-Output "Konnte PID $procId nicht beenden: $($_.Exception.Message)"
        }
    }
    exit 0
}

$conns = Get-NetTCPConnection -State Listen -ErrorAction SilentlyContinue | Sort-Object LocalPort
if ($port) { $conns = $conns | Where-Object { $_.LocalPort -eq $port } }
elseif (-not [string]::IsNullOrWhiteSpace($q)) {
    $conns = $conns | Where-Object {
        $_.LocalPort.ToString().Contains($q) -or ((Get-Process -Id $_.OwningProcess -ErrorAction SilentlyContinue).ProcessName -like "*$q*")
    }
}

$seen = @{}
$count = 0
foreach ($c in $conns) {
    $key = "$($c.LocalPort)/$($c.OwningProcess)"
    if ($seen.ContainsKey($key)) { continue }
    $seen[$key] = $true
    $proc = Get-Process -Id $c.OwningProcess -ErrorAction SilentlyContinue
    $name = if ($proc) { $proc.ProcessName } else { '?' }
    Write-Output ("Port {0,-6} PID {1,-7} {2}" -f $c.LocalPort, $c.OwningProcess, $name)
    $count++
    if ($count -ge 30) { break }
}
if ($count -eq 0) { Write-Output 'Keine passenden Listening-Ports gefunden.' }
else { Write-Output "Tipp: 'port <nummer> kill' beendet den Prozess auf diesem Port." }
