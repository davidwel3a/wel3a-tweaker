# Draws the Wel3a flame logo and writes Assets\logo.png + Assets\icon.ico (PNG-compressed, multi-size).
Add-Type -AssemblyName System.Drawing
$assets = Join-Path $PSScriptRoot '..\src\Wel3aTweaker\Assets'
New-Item -ItemType Directory -Force $assets | Out-Null

function New-Logo([int]$size) {
    $bmp = New-Object System.Drawing.Bitmap $size, $size
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = 'AntiAlias'
    $g.Clear([System.Drawing.Color]::Transparent)
    $s = $size / 256.0
    $g.ScaleTransform($s, $s)

    # rounded dark tile
    $r = 56; $path = New-Object System.Drawing.Drawing2D.GraphicsPath
    $path.AddArc(8, 8, $r, $r, 180, 90); $path.AddArc(248 - $r, 8, $r, $r, 270, 90)
    $path.AddArc(248 - $r, 248 - $r, $r, $r, 0, 90); $path.AddArc(8, 248 - $r, $r, $r, 90, 90); $path.CloseFigure()
    $tile = New-Object System.Drawing.Drawing2D.LinearGradientBrush ([System.Drawing.PointF]::new(0, 0)), ([System.Drawing.PointF]::new(256, 256)),
        ([System.Drawing.Color]::FromArgb(255, 34, 30, 40)), ([System.Drawing.Color]::FromArgb(255, 16, 16, 22))
    $g.FillPath($tile, $path)

    # outer flame
    $f = New-Object System.Drawing.Drawing2D.GraphicsPath
    $f.AddBezier(128, 222, 80, 222, 54, 190, 58, 150)
    $f.AddBezier(58, 150, 62, 112, 94, 92, 100, 44)
    $f.AddBezier(100, 44, 124, 66, 132, 92, 126, 118)
    $f.AddBezier(126, 118, 140, 106, 150, 90, 150, 70)
    $f.AddBezier(150, 70, 186, 100, 206, 138, 200, 170)
    $f.AddBezier(200, 170, 196, 204, 166, 222, 128, 222)
    $f.CloseFigure()
    $outer = New-Object System.Drawing.Drawing2D.LinearGradientBrush ([System.Drawing.PointF]::new(128, 44)), ([System.Drawing.PointF]::new(128, 222)),
        ([System.Drawing.Color]::FromArgb(255, 255, 160, 40)), ([System.Drawing.Color]::FromArgb(255, 255, 60, 46))
    $g.FillPath($outer, $f)

    # inner flame
    $i = New-Object System.Drawing.Drawing2D.GraphicsPath
    $i.AddBezier(128, 210, 104, 210, 92, 194, 94, 174)
    $i.AddBezier(94, 174, 96, 154, 114, 144, 118, 122)
    $i.AddBezier(118, 122, 132, 136, 138, 152, 134, 166)
    $i.AddBezier(134, 166, 144, 160, 150, 150, 152, 140)
    $i.AddBezier(152, 140, 166, 156, 170, 176, 164, 190)
    $i.AddBezier(164, 190, 158, 204, 146, 210, 128, 210)
    $i.CloseFigure()
    $inner = New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::FromArgb(255, 255, 222, 120))
    $g.FillPath($inner, $i)

    $g.Dispose()
    return $bmp
}

function Get-PngBytes($bmp) {
    $ms = New-Object System.IO.MemoryStream
    $bmp.Save($ms, [System.Drawing.Imaging.ImageFormat]::Png)
    return , $ms.ToArray()
}

# logo for the sidebar
$logo = New-Logo 128
$logo.Save((Join-Path $assets 'logo.png'), [System.Drawing.Imaging.ImageFormat]::Png)
$logo.Dispose()

# icon with several sizes (largest first so WPF picks it)
$sizes = 256, 64, 48, 32, 16
$images = foreach ($sz in $sizes) { $b = New-Logo $sz; , (Get-PngBytes $b); $b.Dispose() }

$out = New-Object System.IO.MemoryStream
$w = New-Object System.IO.BinaryWriter $out
$w.Write([uint16]0); $w.Write([uint16]1); $w.Write([uint16]$sizes.Count)
$offset = 6 + 16 * $sizes.Count
for ($k = 0; $k -lt $sizes.Count; $k++) {
    $sz = $sizes[$k]; $len = $images[$k].Length
    $dim = if ($sz -ge 256) { 0 } else { $sz }
    $w.Write([byte]$dim); $w.Write([byte]$dim); $w.Write([byte]0); $w.Write([byte]0)
    $w.Write([uint16]1); $w.Write([uint16]32); $w.Write([uint32]$len); $w.Write([uint32]$offset)
    $offset += $len
}
foreach ($img in $images) { $w.Write($img) }
$w.Flush()
[System.IO.File]::WriteAllBytes((Join-Path $assets 'icon.ico'), $out.ToArray())
Write-Output "Icon written to $assets"
