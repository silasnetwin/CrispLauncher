# CrispRun Plugin: WLAN-Passwort & Netzwerk-Info
# Arg: optional (ignored / filter)
param()
$ErrorActionPreference = 'SilentlyContinue'
Add-Type -AssemblyName System.Windows.Forms

$q = ''
if ($args.Count -gt 0) { $q = ($args -join ' ').Trim() }
if ($q.ToLowerInvariant().StartsWith('wifi')) { $q = $q.Substring(4).Trim() }

$lines = @()
$wifiPassword = $null
$ssid = $null

# Current WLAN interface/SSID
$ifaceOut = netsh wlan show interfaces 2>$null
if ($LASTEXITCODE -eq 0 -and $ifaceOut) {
    foreach ($line in $ifaceOut) {
        if ($line -match '^\s*SSID\s*:\s*(.+?)\s*$' -and $line -notmatch 'BSSID') {
            $ssid = $Matches[1].Trim()
        }
        if ($line -match '^\s*State\s*:\s*(.+?)\s*$') { $state = $Matches[1].Trim() }
        if ($line -match '^\s*Signal\s*:\s*(.+?)\s*$') { $signal = $Matches[1].Trim() }
    }
}

if ($ssid) {
    $profileOut = netsh wlan show profile name="$ssid" key=clear 2>$null
    $key = $null
    foreach ($line in $profileOut) {
        if ($line -match 'Key Content\s*:\s*(.+?)\s*$') { $key = $Matches[1].Trim() }
        if (-not $key -and $line -match 'Schlüsselinhalt\s*:\s*(.+?)\s*$') { $key = $Matches[1].Trim() }
    }
    if ($key) {
        $wifiPassword = $key
        $lines += "WLAN: $ssid | Passwort: $key"
    } else {
        $lines += "WLAN: $ssid | Passwort: (nicht verfügbar / offenes Netz)"
    }
    if ($signal) { $lines += "Signal: $signal" }
} else {
    $lines += 'WLAN: nicht verbunden oder kein WLAN-Adapter gefunden.'
}

# Local IPv4 addresses
$ips = Get-NetIPAddress -AddressFamily IPv4 -ErrorAction SilentlyContinue |
    Where-Object { $_.IPAddress -notlike '127.*' -and $_.IPAddress -notlike '169.254.*' -and $_.PrefixOrigin -ne 'WellKnown' } |
    Select-Object -ExpandProperty IPAddress -Unique
if ($ips) {
    foreach ($ip in $ips) { $lines += "IPv4: $ip" }
} else {
    # fallback
    $ipfallback = (ipconfig | Select-String -Pattern 'IPv4|IPv4-Adresse' | Select-Object -First 5 | ForEach-Object { ($_ -split ':')[-1].Trim() }) -join ', '
    if ($ipfallback) { $lines += "IPv4: $ipfallback" } else { $lines += 'IPv4: nicht gefunden' }
}

# Gateway
$gw = Get-NetRoute -AddressFamily IPv4 -DestinationPrefix '0.0.0.0/0' -ErrorAction SilentlyContinue |
    Sort-Object -Property RouteMetric | Select-Object -First 1 -ExpandProperty NextHop
if (-not $gw) {
    $gw = (ipconfig | Select-String -Pattern 'Default Gateway|Standardgateway' | ForEach-Object { ($_ -split ':')[-1].Trim() } | Where-Object { $_ -and $_ -ne '' } | Select-Object -First 1)
}
if ($gw) { $lines += "Gateway: $gw" } else { $lines += 'Gateway: nicht gefunden' }

if ($wifiPassword) {
    try { [System.Windows.Forms.Clipboard]::SetText($wifiPassword) } catch { }
    $lines += '(WLAN-Passwort in Zwischenablage kopiert)'
}

foreach ($l in $lines) { Write-Output $l }
