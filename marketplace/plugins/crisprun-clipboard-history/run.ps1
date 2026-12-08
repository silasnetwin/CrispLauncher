# CrispRun Plugin: Clipboard History
# Arg: optional search/filter term
param()
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Windows.Forms

$dataDir = Join-Path $env:APPDATA 'CrispSuite\plugin-data'
New-Item -ItemType Directory -Force -Path $dataDir | Out-Null
$store = Join-Path $dataDir 'clipboard-history.json'

$items = @()
if (Test-Path -LiteralPath $store) {
    try { $raw = Get-Content -LiteralPath $store -Raw -ErrorAction Stop; if ($raw) { $items = @(ConvertFrom-Json -InputObject $raw) } } catch { $items = @() }
}

# Read current clipboard (text)
$clip = $null
try { if ([System.Windows.Forms.Clipboard]::ContainsText()) { $clip = [System.Windows.Forms.Clipboard]::GetText() } } catch { $clip = $null }
if (-not [string]::IsNullOrWhiteSpace($clip)) {
    $clip = $clip.Trim()
    if ($clip.Length -gt 2000) { $clip = $clip.Substring(0,2000) }
    # de-dup: move to top if same
    $items = @($items | Where-Object { $_ -ne $clip })
    $items = @($clip) + @($items)
    if ($items.Count -gt 25) { $items = @($items | Select-Object -First 25) }
    try { $items | ConvertTo-Json -Depth 3 | Set-Content -LiteralPath $store -Encoding UTF8 } catch { }
}

$q = ''
if ($args.Count -gt 0) { $q = ($args -join ' ').Trim()
if ($q.ToLowerInvariant().StartsWith('clip ')) { $q = $q.Substring(5).Trim() }
elseif ($q.ToLowerInvariant() -eq 'clip') { $q = '' } }

$shown = @($items)
if (-not [string]::IsNullOrWhiteSpace($q)) {
    $shown = @($items | Where-Object { $_ -and $_.ToLowerInvariant().Contains($q.ToLowerInvariant()) })
}

if ($shown.Count -eq 0) {
    Write-Output '(Clipboard-Verlauf leer)'
    exit 0
}

$idx = 1
foreach ($entry in $shown | Select-Object -First 25) {
    $oneLine = ($entry -replace "[\r\n]+", ' ').Trim()
    if ($oneLine.Length -gt 120) { $oneLine = $oneLine.Substring(0,117) + '...' }
    Write-Output ("[{0}] {1}" -f $idx, $oneLine)
    $idx++
}
