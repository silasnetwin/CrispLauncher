# CrispRun Plugin: Passwort- & Secret-Generator
# Arg: optional length (default 20, range 8..128)
param()
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Windows.Forms

$q = ''
if ($args.Count -gt 0) { $q = ($args -join ' ').Trim() }
if ($q.ToLowerInvariant().StartsWith('pw ')) { $q = $q.Substring(3).Trim() }
elseif ($q.ToLowerInvariant() -eq 'pw') { $q = '' }

$len = 20
if ($q -match '(\d+)') {
    $n = [int]$Matches[1]
    if ($n -lt 8) { $n = 8 }
    if ($n -gt 128) { $n = 128 }
    $len = $n
}

function Get-RandomBytes([int]$count) {
    $bytes = New-Object byte[] $count
    $rng = [System.Security.Cryptography.RandomNumberGenerator]::Create()
    try { $rng.GetBytes($bytes) } finally { $rng.Dispose() }
    return $bytes
}

function New-Secret([string]$alphabet, [int]$length) {
    $chars = $alphabet.ToCharArray()
    $result = New-Object char[] $length
    $bytes = Get-RandomBytes ($length * 4)
    for ($i = 0; $i -lt $length; $i++) {
        $val = [BitConverter]::ToUInt32($bytes, $i * 4)
        $result[$i] = $chars[$val % $chars.Length]
    }
    return -join $result
}

$upper = 'ABCDEFGHJKLMNPQRSTUVWXYZ'
$lower = 'abcdefghijkmnopqrstuvwxyz'
$digits = '23456789'
$special = '!@#$%^&*()-_=+[]{}:,.?'
$all = $upper + $lower + $digits + $special
$alnum = $upper + $lower + $digits

# Ensure strong password contains all classes
$strong = New-Secret $all $len
# guarantee at least one of each class by replacing first 4 chars deterministically from random picks
$req = @(
    (New-Secret $upper 1),
    (New-Secret $lower 1),
    (New-Secret $digits 1),
    (New-Secret $special 1)
)
$charsArr = $strong.ToCharArray()
for ($i = 0; $i -lt $req.Count -and $i -lt $charsArr.Length; $i++) { $charsArr[$i] = $req[$i][0] }
# shuffle
$shuffleBytes = Get-RandomBytes ($charsArr.Length * 4)
for ($i = $charsArr.Length - 1; $i -gt 0; $i--) {
    $j = [int]([BitConverter]::ToUInt32($shuffleBytes, $i * 4) % ($i + 1))
    $tmp = $charsArr[$i]; $charsArr[$i] = $charsArr[$j]; $charsArr[$j] = $tmp
}
$strong = -join $charsArr

$alnumPw = New-Secret $alnum $len

$apiBytes = Get-RandomBytes 32
$apiKey = [Convert]::ToBase64String($apiBytes).TrimEnd('=').Replace('+','-').Replace('/','_')

$hexBytes = Get-RandomBytes 24
$hex = ([BitConverter]::ToString($hexBytes)).Replace('-','').ToLowerInvariant()

$uuid = [guid]::NewGuid().ToString()

try { [System.Windows.Forms.Clipboard]::SetText($strong) } catch { }

Write-Output "Passwort (stark): $strong"
Write-Output "Passwort (alphanumerisch): $alnumPw"
Write-Output "API-Key (Base64URL, 32 Byte): $apiKey"
Write-Output "Secret (Hex, 24 Byte): $hex"
Write-Output "UUID v4: $uuid"
Write-Output "(Starkes Passwort in Zwischenablage kopiert, Länge: $len)"
