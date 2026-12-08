# CrispShot Plugin: Auto-Upload & Markdown Link
# Arg: image path
param()
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Windows.Forms

$imgPath = ''
if ($args.Count -gt 0) { $imgPath = $args[0] }
if (-not $imgPath -or -not (Test-Path -LiteralPath $imgPath)) { Write-Error 'Kein gültiger Bildpfad übergeben.'; exit 1 }

$outDir = Join-Path ([Environment]::GetFolderPath('MyPictures')) 'CrispShot'
New-Item -ItemType Directory -Force -Path $outDir | Out-Null
$name = 'screenshot_' + (Get-Date -Format 'yyyyMMdd_HHmmss') + '.png'
$dest = Join-Path $outDir $name
Copy-Item -LiteralPath $imgPath -Destination $dest -Force

$uri = 'file:///' + ($dest -replace '\\','/')
$md = "![Screenshot]($uri)"
try { [System.Windows.Forms.Clipboard]::SetText($md) } catch { }
Write-Output $md
