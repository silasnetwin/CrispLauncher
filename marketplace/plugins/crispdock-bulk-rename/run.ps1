# CrispDock Plugin: Bulk-Umbenennen & Web-Sanitizer
# Args: dropped file paths
$ErrorActionPreference = 'Stop'

$paths = @($args | Where-Object { $_ -and (Test-Path -LiteralPath $_ -PathType Leaf) })
if ($paths.Count -eq 0) {
    Write-Output 'Keine gültigen Dateien übergeben.'
    exit 0
}

function Sanitize-Name([string]$name) {
    $s = $name
    $s = $s.Replace([string][char]0x00E4,'ae').Replace([string][char]0x00F6,'oe').Replace([string][char]0x00FC,'ue')
    $s = $s.Replace([string][char]0x00C4,'Ae').Replace([string][char]0x00D6,'Oe').Replace([string][char]0x00DC,'Ue')
    $s = $s.Replace([string][char]0x00DF,'ss')
    $s = $s -replace '\s+', '-'
    # keep letters, digits, dot, underscore, dash
    $s = [regex]::Replace($s, '[^A-Za-z0-9._-]', '')
    $s = [regex]::Replace($s, '-{2,}', '-')
    $s = $s.Trim('-', '.', ' ')
    if ([string]::IsNullOrWhiteSpace($s)) { $s = 'datei' }
    return $s
}

$datePrefix = Get-Date -Format 'yyyy-MM-dd_'
$renamed = 0
$skipped = 0

foreach ($p in $paths) {
    try {
        $item = Get-Item -LiteralPath $p
        $dir = $item.DirectoryName
        $ext = $item.Extension.ToLowerInvariant()
        $base = [System.IO.Path]::GetFileNameWithoutExtension($item.Name)
        $clean = Sanitize-Name $base

        # avoid double date prefix
        if ($clean -match '^\d{4}-\d{2}-\d{2}[_-]') {
            $newBase = $clean
        } else {
            $newBase = $datePrefix + $clean
        }

        $candidate = Join-Path $dir ($newBase + $ext)
        $n = 1
        while ((Test-Path -LiteralPath $candidate) -and ($candidate -ne $item.FullName)) {
            $candidate = Join-Path $dir ("{0}_{1:D2}{2}" -f $newBase, $n, $ext)
            $n++
        }

        if ($candidate -ieq $item.FullName) {
            $skipped++
            Write-Output "Übersprungen (bereits sauber): $($item.Name)"
            continue
        }

        Rename-Item -LiteralPath $item.FullName -NewName ([System.IO.Path]::GetFileName($candidate))
        $renamed++
        Write-Output "Umbenannt: $($item.Name) -> $([System.IO.Path]::GetFileName($candidate))"
    } catch {
        $skipped++
        Write-Output "Fehler: $([System.IO.Path]::GetFileName($p)) - $($_.Exception.Message)"
    }
}

Write-Output "Fertig: $renamed umbenannt, $skipped übersprungen."
