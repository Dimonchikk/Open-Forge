# Draws the Open Forge app icon: white four-point sparkles on a warm orange rounded square.
param([string]$OutDir)
Add-Type -AssemblyName System.Drawing
function New-Star([System.Drawing.Drawing2D.GraphicsPath]$p, [double]$cx, [double]$cy, [double]$r) {
    $k = $r * 0.13
    $top = New-Object System.Drawing.PointF ([float]$cx), ([float]($cy - $r))
    $right = New-Object System.Drawing.PointF ([float]($cx + $r)), ([float]$cy)
    $bottom = New-Object System.Drawing.PointF ([float]$cx), ([float]($cy + $r))
    $left = New-Object System.Drawing.PointF ([float]($cx - $r)), ([float]$cy)
    $c1 = New-Object System.Drawing.PointF ([float]($cx + $k)), ([float]($cy - $k))
    $c2 = New-Object System.Drawing.PointF ([float]($cx + $k)), ([float]($cy + $k))
    $c3 = New-Object System.Drawing.PointF ([float]($cx - $k)), ([float]($cy + $k))
    $c4 = New-Object System.Drawing.PointF ([float]($cx - $k)), ([float]($cy - $k))
    $p.StartFigure()
    $p.AddBezier($top, $c1, $c1, $right)
    $p.AddBezier($right, $c2, $c2, $bottom)
    $p.AddBezier($bottom, $c3, $c3, $left)
    $p.AddBezier($left, $c4, $c4, $top)
    $p.CloseFigure()
}
function Draw([int]$s) {
    $bmp = New-Object System.Drawing.Bitmap $s, $s, ([System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = 'AntiAlias'; $g.PixelOffsetMode = 'HighQuality'; $g.Clear([System.Drawing.Color]::Transparent)
    $m = $s / 256.0
    $pad = 6 * $m; $w = $s - 2 * $pad; $rad = 56 * $m
    $rect = New-Object System.Drawing.Drawing2D.GraphicsPath
    $d = 2 * $rad
    $rect.AddArc($pad, $pad, $d, $d, 180, 90); $rect.AddArc($pad + $w - $d, $pad, $d, $d, 270, 90)
    $rect.AddArc($pad + $w - $d, $pad + $w - $d, $d, $d, 0, 90); $rect.AddArc($pad, $pad + $w - $d, $d, $d, 90, 90); $rect.CloseFigure()
    $p0 = New-Object System.Drawing.PointF 0, 0
    $p1 = New-Object System.Drawing.PointF $s, $s
    $grad = New-Object System.Drawing.Drawing2D.LinearGradientBrush $p0, $p1, ([System.Drawing.Color]::FromArgb(255, 0xF0, 0x9E, 0x76)), ([System.Drawing.Color]::FromArgb(255, 0xC2, 0x55, 0x38))
    $g.FillPath($grad, $rect)
    $stars = New-Object System.Drawing.Drawing2D.GraphicsPath
    New-Star $stars (118 * $m) (136 * $m) (80 * $m)
    New-Star $stars (192 * $m) (66 * $m) (24 * $m)
    $g.FillPath([System.Drawing.Brushes]::White, $stars)
    $g.Dispose()
    return $bmp
}
New-Item -ItemType Directory -Force $OutDir | Out-Null
$sizes = 16, 20, 24, 32, 40, 48, 64, 128, 256
$pngs = @()
foreach ($s in $sizes) {
    $bmp = Draw $s
    $ms = New-Object System.IO.MemoryStream
    $bmp.Save($ms, [System.Drawing.Imaging.ImageFormat]::Png)
    if ($s -eq 256) { $bmp.Save((Join-Path $OutDir 'icon.png'), [System.Drawing.Imaging.ImageFormat]::Png) }
    if ($s -eq 128) { $bmp.Save((Join-Path $OutDir 'icon-128.png'), [System.Drawing.Imaging.ImageFormat]::Png) }
    $pngs += , $ms.ToArray()
    $bmp.Dispose()
}
# ICO with PNG-compressed images (Windows Vista and newer).
$fs = [System.IO.File]::Create((Join-Path $OutDir 'icon.ico'))
$bw = New-Object System.IO.BinaryWriter $fs
$bw.Write([uint16]0); $bw.Write([uint16]1); $bw.Write([uint16]$sizes.Count)
$offset = 6 + 16 * $sizes.Count
for ($i = 0; $i -lt $sizes.Count; $i++) {
    $s = $sizes[$i]; $len = $pngs[$i].Length
    $bw.Write([byte]($(if ($s -ge 256) { 0 } else { $s }))); $bw.Write([byte]($(if ($s -ge 256) { 0 } else { $s })))
    $bw.Write([byte]0); $bw.Write([byte]0); $bw.Write([uint16]1); $bw.Write([uint16]32)
    $bw.Write([uint32]$len); $bw.Write([uint32]$offset); $offset += $len
}
foreach ($p in $pngs) { $bw.Write($p) }
$bw.Close()
Get-ChildItem $OutDir | Select-Object Name, Length | Format-Table -AutoSize | Out-String
