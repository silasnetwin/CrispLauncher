# CrispRun Plugin: Color Picker & HEX/RGB
# Arg: optional color value (HEX or rgb(...)) or empty to pick pixel under cursor
param()
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing
Add-Type -AssemblyName System.Windows.Forms

function Parse-Color([string]$colorInput) {
    $s = $colorInput.Trim()
    if ($s -match '^#?([0-9a-fA-F]{6})$') {
        $hex = $Matches[1].ToUpperInvariant()
        $r = [Convert]::ToInt32($hex.Substring(0,2),16)
        $g = [Convert]::ToInt32($hex.Substring(2,2),16)
        $b = [Convert]::ToInt32($hex.Substring(4,2),16)
        return ,@($r,$g,$b)
    }
    if ($s -match '^#?([0-9a-fA-F]{3})$') {
        $h = $Matches[1].ToUpperInvariant()
        $r = [Convert]::ToInt32("$($h[0])$($h[0])",16)
        $g = [Convert]::ToInt32("$($h[1])$($h[1])",16)
        $b = [Convert]::ToInt32("$($h[2])$($h[2])",16)
        return ,@($r,$g,$b)
    }
    if ($s -match 'rgb\s*\(\s*(\d{1,3})\s*[, ]\s*(\d{1,3})\s*[, ]\s*(\d{1,3})\s*\)') {
        return @([int]$Matches[1],[int]$Matches[2],[int]$Matches[3])
    }
    return $null
}
function To-Hsl([int]$r,[int]$g,[int]$b) {
    $rf=$r/255.0; $gf=$g/255.0; $bf=$b/255.0
    $max=[Math]::Max($rf,[Math]::Max($gf,$bf)); $min=[Math]::Min($rf,[Math]::Min($gf,$bf))
    $l=($max+$min)/2.0
    if ($max -eq $min) { return @(0,[int][Math]::Round($l*100),[int][Math]::Round($l*100)) } # h,s,l% simplified
    $d=$max-$min
    $s = if ($l -gt 0.5) { $d/(2.0-$max-$min) } else { $d/($max+$min) }
    if ($max -eq $rf) { $h = (($gf-$bf)/$d) % 6 }
    elseif ($max -eq $gf) { $h = (($bf-$rf)/$d) + 2 }
    else { $h = (($rf-$gf)/$d) + 4 }
    $h = $h * 60
    if ($h -lt 0) { $h += 360 }
    return @([int][Math]::Round($h), [int][Math]::Round($s*100), [int][Math]::Round($l*100))
}

$q = ''
if ($args.Count -gt 0) { $q = ($args -join ' ').Trim()
if ($q.ToLowerInvariant().StartsWith('color ')) { $q = $q.Substring(6).Trim() } }

$rgb = $null
$source = ''
if (-not [string]::IsNullOrWhiteSpace($q)) {
    $rgb = Parse-Color $q
    $source = 'Eingabe'
}
if ($null -eq $rgb) {
    $pos = [System.Windows.Forms.Cursor]::Position
    $bmp = New-Object System.Drawing.Bitmap(1,1)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.CopyFromScreen($pos.X, $pos.Y, 0, 0, [System.Drawing.Size]::new(1,1))
    $g.Dispose()
    $c = $bmp.GetPixel(0,0)
    $bmp.Dispose()
    $rgb = @([int]$c.R,[int]$c.G,[int]$c.B)
    $source = "Mauszeiger ($($pos.X),$($pos.Y))"
}

$r=[int]$rgb[0]; $g=[int]$rgb[1]; $b=[int]$rgb[2]
$hex = ('#{0:X2}{1:X2}{2:X2}' -f $r,$g,$b)
$hsl = To-Hsl $r $g $b
try { [System.Windows.Forms.Clipboard]::SetText($hex) } catch { }
Write-Output "HEX: $hex"
Write-Output "RGB: rgb($r, $g, $b)"
Write-Output "HSL: hsl($($hsl[0]), $($hsl[1])%, $($hsl[2])%)"
Write-Output "Quelle: $source"
Write-Output "(HEX in Zwischenablage kopiert)"
