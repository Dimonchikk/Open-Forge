# Open Forge mascot "Iskryk" (a little pixel flame on an anvil) -> icon.ico, icon.png, icon-128.png, mascot.png
# Usage:  pwsh -File tools/make_mascot.ps1 <output folder>
# The mascot is a 15x16 pixel grid, so 16 px and 32 px icons are pixel-perfect.
param([Parameter(Mandatory)][string]$OutDir)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing

# R red edge, O orange, Y yellow heart, W eye, K pupil / mouth, S light steel, D dark steel, . empty
$grid = @(
    '.......R.......',
    '.......RR......',
    '...R...ROR.....',
    '...RR.ROOR.....',
    '..RORRROOR..R..',
    '..ROOROOOORRR..',
    '..ROOOOOOOOOR..',
    '.ROOWWOOOWWOOR.',
    '.ROOWKOOOWKOOR.',
    '.ROYWKYYYWKYOR.',
    '.ROYYYYYYYYYOR.',
    '..ROYYKKKYYOR..',
    '..RROYYKYYORR..',
    '....RROOORR....',
    '.SSSSSSSSSSSSS.',
    '....DDDDDDD....'
)
$colors = @{
    'R' = [System.Drawing.Color]::FromArgb(255, 0xE5, 0x3E, 0x1B)
    'O' = [System.Drawing.Color]::FromArgb(255, 0xFF, 0x8C, 0x1A)
    'Y' = [System.Drawing.Color]::FromArgb(255, 0xFF, 0xD0, 0x3B)
    'W' = [System.Drawing.Color]::FromArgb(255, 0xFF, 0xFF, 0xFF)
    'K' = [System.Drawing.Color]::FromArgb(255, 0x2B, 0x16, 0x2E)
    'S' = [System.Drawing.Color]::FromArgb(255, 0xA9, 0xB7, 0xCC)
    'D' = [System.Drawing.Color]::FromArgb(255, 0x6B, 0x7A, 0x94)
}
$cols = 15; $rows = $grid.Count
foreach ($r in $grid) { if ($r.Length -ne $cols) { throw "Bad row: $r" } }

function Add-Mascot($g, [int]$x0, [int]$y0, [int]$cell) {
    $g.SmoothingMode = 'None'
    for ($y = 0; $y -lt $rows; $y++) {
        for ($x = 0; $x -lt $cols; $x++) {
            $c = [string]$grid[$y][$x]
            if ($c -eq '.') { continue }
            $brush = [System.Drawing.SolidBrush]::new($colors[$c])
            $g.FillRectangle($brush, $x0 + $x * $cell, $y0 + $y * $cell, $cell, $cell)
            $brush.Dispose()
        }
    }
}

function New-Canvas([int]$w, [int]$h) {
    return [System.Drawing.Bitmap]::new($w, $h, [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
}

# Icon of a given size. 16 and 32 px: the mascot alone, edge to edge. Larger: on a night-violet tile.
function New-IconImage([int]$s) {
    $bmp = New-Canvas $s $s
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.Clear([System.Drawing.Color]::Transparent)
    if ($s -eq 16 -or $s -eq 32) { $cell = [int]($s / 16) }
    else {
        $g.SmoothingMode = 'AntiAlias'
        $g.PixelOffsetMode = 'HighQuality'
        $d = $s * 0.46
        $w = $s - 1
        $tile = [System.Drawing.Drawing2D.GraphicsPath]::new()
        $tile.AddArc(0, 0, $d, $d, 180, 90)
        $tile.AddArc($w - $d, 0, $d, $d, 270, 90)
        $tile.AddArc($w - $d, $w - $d, $d, $d, 0, 90)
        $tile.AddArc(0, $w - $d, $d, $d, 90, 90)
        $tile.CloseFigure()
        $grad = [System.Drawing.Drawing2D.LinearGradientBrush]::new(
            [System.Drawing.Point]::new(0, 0), [System.Drawing.Point]::new(0, $s),
            [System.Drawing.Color]::FromArgb(255, 0x46, 0x35, 0x6B), [System.Drawing.Color]::FromArgb(255, 0x1E, 0x18, 0x38))
        $g.FillPath($grad, $tile)
        $grad.Dispose(); $tile.Dispose()
        $g.PixelOffsetMode = 'Half'
        $cell = [Math]::Max(1, [int][Math]::Floor($s * 0.80 / $rows))
    }
    Add-Mascot $g ([int][Math]::Floor(($s - $cols * $cell) / 2)) ([int][Math]::Floor(($s - $rows * $cell) / 2)) $cell
    $g.Dispose()
    return $bmp
}

New-Item -ItemType Directory -Force $OutDir | Out-Null
$OutDir = (Resolve-Path $OutDir).Path
$png = [System.Drawing.Imaging.ImageFormat]::Png

# The mascot alone on a transparent background - for the greeting inside the app.
$m = New-Canvas ($cols * 16) ($rows * 16)
$mg = [System.Drawing.Graphics]::FromImage($m)
$mg.PixelOffsetMode = 'Half'
Add-Mascot $mg 0 0 16
$mg.Dispose()
$m.Save((Join-Path $OutDir 'mascot.png'), $png)
$m.Dispose()

$sizes = 16, 20, 24, 32, 40, 48, 64, 128, 256
$images = [System.Collections.Generic.List[byte[]]]::new()
foreach ($s in $sizes) {
    $bmp = New-IconImage $s
    $ms = [System.IO.MemoryStream]::new()
    $bmp.Save($ms, $png)
    $images.Add($ms.ToArray())
    if ($s -eq 256) { $bmp.Save((Join-Path $OutDir 'icon.png'), $png) }
    if ($s -eq 128) { $bmp.Save((Join-Path $OutDir 'icon-128.png'), $png) }
    $bmp.Dispose()
}

# ICO container with PNG images (Windows Vista and newer).
$bw = [System.IO.BinaryWriter]::new([System.IO.File]::Create((Join-Path $OutDir 'icon.ico')))
$bw.Write([uint16]0); $bw.Write([uint16]1); $bw.Write([uint16]$sizes.Count)
$offset = 6 + 16 * $sizes.Count
for ($i = 0; $i -lt $sizes.Count; $i++) {
    $dim = [byte]($sizes[$i] % 256)   # 256 is stored as 0
    $bw.Write($dim); $bw.Write($dim); $bw.Write([byte]0); $bw.Write([byte]0)
    $bw.Write([uint16]1); $bw.Write([uint16]32)
    $bw.Write([uint32]$images[$i].Length); $bw.Write([uint32]$offset)
    $offset += $images[$i].Length
}
foreach ($img in $images) { $bw.Write($img) }
$bw.Close()
Get-ChildItem $OutDir | ForEach-Object { "$($_.Name)  $($_.Length)" }
