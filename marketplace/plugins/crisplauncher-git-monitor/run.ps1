# CrispLauncher Plugin: CrispSuite Git-Repo & Release-Monitor
# Scans C:\Users\silas\Documents\dev for git repos and shows status
param()
$ErrorActionPreference = 'SilentlyContinue'
Add-Type -AssemblyName System.Windows.Forms

$dev = 'C:\Users\silas\Documents\dev'
if (-not (Test-Path -LiteralPath $dev)) {
    Write-Output "Dev-Ordner nicht gefunden: $dev"
    exit 1
}

$repos = @()
Get-ChildItem -LiteralPath $dev -Directory -ErrorAction SilentlyContinue | ForEach-Object {
    $gitDir = Join-Path $_.FullName '.git'
    if (Test-Path -LiteralPath $gitDir) {
        $name = $_.Name
        $branch = (git -C $_.FullName rev-parse --abbrev-ref HEAD 2>$null)
        if (-not $branch) { $branch = '?' }
        $dirty = (git -C $_.FullName status --porcelain 2>$null)
        $dirtyCount = 0
        if ($dirty) { $dirtyCount = @($dirty | Where-Object { $_ -ne '' }).Count }
        $last = (git -C $_.FullName log -1 --oneline 2>$null)
        if (-not $last) { $last = '(kein Commit)' }
        $status = if ($dirtyCount -gt 0) { "DIRTY ($dirtyCount Änderung(en))" } else { 'clean' }
        $repos += [pscustomobject]@{
            Name = $name
            Branch = ($branch | Out-String).Trim()
            Status = $status
            Last = ($last | Out-String).Trim()
            DirtyCount = $dirtyCount
        }
    }
}

if ($repos.Count -eq 0) {
    $msg = "Keine Git-Repositories unter $dev gefunden."
    try { [System.Windows.Forms.Clipboard]::SetText($msg) } catch { }
    [System.Windows.Forms.MessageBox]::Show($msg, 'CrispSuite Git Monitor', 'OK', 'Information') | Out-Null
    Write-Output $msg
    exit 0
}

$lines = @()
$lines += "CrispSuite Git Monitor - $(Get-Date -Format 'yyyy-MM-dd HH:mm:ss')"
$lines += "Repos: $($repos.Count)"
$lines += ''
foreach ($r in ($repos | Sort-Object -Property @{Expression='DirtyCount';Descending=$true}, @{Expression='Name';Descending=$false})) {
    $lines += "[$($r.Status)] $($r.Name) ($($r.Branch))"
    $lines += "  last: $($r.Last)"
}
$dirtyTotal = ($repos | Where-Object { $_.DirtyCount -gt 0 }).Count
$lines += ''
$lines += "Zusammenfassung: $dirtyTotal mit Änderungen, $($repos.Count - $dirtyTotal) clean."

$report = $lines -join [Environment]::NewLine
try { [System.Windows.Forms.Clipboard]::SetText($report) } catch { }

# Show compact MessageBox (trim if very long)
$display = $report
if ($display.Length -gt 1200) { $display = $display.Substring(0,1197) + '...' }
[System.Windows.Forms.MessageBox]::Show($display, 'CrispSuite Git Monitor', 'OK', 'Information') | Out-Null

Write-Output $report
