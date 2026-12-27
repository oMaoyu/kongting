using namespace System.Drawing
using namespace System.Drawing.Drawing2D
using namespace System.IO

$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing

$art = [Bitmap]::new(1024, 1024)
$g = [Graphics]::FromImage($art)
$g.SmoothingMode = [SmoothingMode]::AntiAlias
$g.ScaleTransform(4, 4)

$tile = [GraphicsPath]::new()
$tile.AddArc(3, 3, 116, 116, 180, 90)
$tile.AddArc(137, 3, 116, 116, 270, 90)
$tile.AddArc(137, 137, 116, 116, 0, 90)
$tile.AddArc(3, 137, 116, 116, 90, 90)
$tile.CloseFigure()
$sky = [LinearGradientBrush]::new([Point]::new(0, 0), [Point]::new(194, 289),
    [Color]::FromArgb(31, 30, 93), [Color]::FromArgb(10, 156, 192))
$g.FillPath($sky, $tile)

$moon = [GraphicsPath]::new()
$moon.AddArc(36, 51, 168, 168, -103, -244)
$moon.AddArc(80, 32, 143, 143, 45, 180)
$moon.CloseFigure()
$light = [LinearGradientBrush]::new([Point]::new(0, 45), [Point]::new(0, 228),
    [Color]::White, [Color]::FromArgb(208, 250, 255))
$g.FillPath($light, $moon)

$star = [GraphicsPath]::new()
$star.AddBezier(151, 42, 157, 72, 162, 79, 189, 85)
$star.AddBezier(189, 85, 162, 91, 157, 98, 151, 128)
$star.AddBezier(151, 128, 145, 98, 140, 91, 113, 85)
$star.AddBezier(113, 85, 140, 79, 145, 72, 151, 42)
$gold = [SolidBrush]::new([Color]::FromArgb(255, 219, 114))
$g.FillPath($gold, $star)
$g.FillEllipse($gold, 193, 44, 14, 14)
foreach ($resource in $g, $star, $gold, $moon, $light, $tile, $sky) { $resource.Dispose() }

$sizes = 16, 32, 48, 256
$icon = [BinaryWriter]::new([File]::Create((Join-Path $PSScriptRoot 'app.ico')))
try {
    $icon.Write([uint16]0)
    $icon.Write([uint16]1)
    $icon.Write([uint16]$sizes.Count)
    # ICO stores 256 as zero. PNG data follows all 16-byte directory entries.
    $offset = 6 + 16 * $sizes.Count
    foreach ($size in $sizes) {
        $frame = [Bitmap]::new($size, $size)
        $canvas = [Graphics]::FromImage($frame)
        $canvas.InterpolationMode = [InterpolationMode]::HighQualityBicubic
        $canvas.PixelOffsetMode = [PixelOffsetMode]::Half
        $canvas.DrawImage($art, 0, 0, $size, $size)
        $canvas.Dispose()
        $png = [MemoryStream]::new()
        $frame.Save($png, [Imaging.ImageFormat]::Png)
        $frame.Dispose()

        $icon.Write([byte]($size % 256))
        $icon.Write([byte]($size % 256))
        $icon.Write([uint16]0)
        $icon.Write([uint16]1)
        $icon.Write([uint16]32)
        $icon.Write([int]$png.Length)
        $icon.Write([int]$offset)
        $nextEntry = $icon.BaseStream.Position
        $icon.BaseStream.Position = $offset
        $icon.Write($png.ToArray())
        $offset += $png.Length
        $icon.BaseStream.Position = $nextEntry
        $png.Dispose()
    }
} finally {
    $icon.Dispose()
    $art.Dispose()
}
