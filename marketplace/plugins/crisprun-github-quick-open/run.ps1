# CrispRun Plugin: GitHub Repo Quick Open
# Arg: query string
param()
$q = ''
if ($args.Count -gt 0) { $q = ($args -join ' ').Trim()
if ($q.ToLowerInvariant().StartsWith('gh ')) { $q = $q.Substring(3).Trim() } }

if ([string]::IsNullOrWhiteSpace($q)) {
    $url = 'https://github.com'
} elseif ($q -match '^[A-Za-z0-9_.-]+/[A-Za-z0-9_.-]+$') {
    $url = 'https://github.com/' + $q
} elseif ($q -match '^https?://github\.com') {
    $url = $q
} else {
    $url = 'https://github.com/search?q=' + [Uri]::EscapeDataString($q) + '&type=repositories'
}
Start-Process $url
Write-Output "Geöffnet: $url"
