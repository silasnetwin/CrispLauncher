# CrispRun Plugin: Quick Snippets & Textbausteine
# Arg: optional snippet name/filter
param()
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Windows.Forms

$dataDir = Join-Path $env:APPDATA 'CrispSuite\plugin-data'
New-Item -ItemType Directory -Force -Path $dataDir | Out-Null
$store = Join-Path $dataDir 'snippets.json'

$defaults = [ordered]@{
    'datum'     = (Get-Date -Format 'dd.MM.yyyy')
    'zeit'      = (Get-Date -Format 'HH:mm')
    'mail'      = "Hallo,`n`nvielen Dank für deine Nachricht.`n`nBeste Grüße`nSilas"
    'signatur'  = "Beste Grüße`nSilas"
    'lorem'     = 'Lorem ipsum dolor sit amet, consectetur adipiscing elit. Sed do eiusmod tempor incididunt ut labore et dolore magna aliqua.'
    'uuid'      = [guid]::NewGuid().ToString()
}

$snips = $null
if (Test-Path -LiteralPath $store) {
    try { $snips = Get-Content -LiteralPath $store -Raw -ErrorAction Stop | ConvertFrom-Json -ErrorAction Stop } catch { $snips = $null }
}
if ($null -eq $snips) {
    $snips = [pscustomobject]$defaults
    try { $snips | ConvertTo-Json -Depth 4 | Set-Content -LiteralPath $store -Encoding UTF8 } catch { }
}

# Always refresh dynamic ones
$snips.PSObject.Properties.Remove('datum') | Out-Null
$snips.PSObject.Properties.Remove('zeit') | Out-Null
$snips.PSObject.Properties.Remove('uuid') | Out-Null
$snips | Add-Member -NotePropertyName 'datum' -NotePropertyValue (Get-Date -Format 'dd.MM.yyyy') -Force
$snips | Add-Member -NotePropertyName 'zeit' -NotePropertyValue (Get-Date -Format 'HH:mm') -Force
$snips | Add-Member -NotePropertyName 'uuid' -NotePropertyValue ([guid]::NewGuid().ToString()) -Force

$q = ''
if ($args.Count -gt 0) { $q = ($args -join ' ').Trim()
if ($q.ToLowerInvariant().StartsWith('snip ')) { $q = $q.Substring(5).Trim() }
$q = $q.ToLowerInvariant() }

$props = @($snips.PSObject.Properties)
if (-not [string]::IsNullOrWhiteSpace($q)) {
    $props = @($props | Where-Object { $_.Name.ToLowerInvariant().Contains($q) -or ($_.Value.ToString().ToLowerInvariant().Contains($q)) })
}

if ($props.Count -eq 0) {
    Write-Output "Kein Snippet gefunden für '$q'."
    Write-Output "Verfügbare Snippets: $((($snips.PSObject.Properties | Select-Object -ExpandProperty Name) -join ', '))"
    exit 0
}

# If exact match, copy value to clipboard
$exact = $props | Where-Object { $_.Name.ToLowerInvariant() -eq $q } | Select-Object -First 1
if ($exact) {
    $val = $exact.Value.ToString()
    try { [System.Windows.Forms.Clipboard]::SetText($val) } catch { }
    Write-Output "$($exact.Name): $val"
    Write-Output '(In Zwischenablage kopiert)'
    exit 0
}

foreach ($p in $props | Select-Object -First 20) {
    $val = $p.Value.ToString().Replace("`r",'').Replace("`n",' ⏎ ')
    if ($val.Length -gt 100) { $val = $val.Substring(0,97) + '...' }
    Write-Output "$($p.Name): $val"
}
Write-Output "Tipp: 'snip <name>' kopiert den Baustein direkt in die Zwischenablage."
