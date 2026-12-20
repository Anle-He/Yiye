$ErrorActionPreference = 'Stop'

Add-Type -AssemblyName WindowsBase, PresentationCore

$appRoot = Join-Path (Split-Path -Parent $PSScriptRoot) 'src\Yiye.App'
$assets = Join-Path $appRoot 'Assets'
[xml]$theme = Get-Content -LiteralPath (Join-Path $appRoot 'Themes\Palette.xaml') -Raw -Encoding UTF8

function Get-ThemeColor([string] $key) {
    $entry = $theme.SelectSingleNode("//*[@*[local-name()='Key']='$key']")
    if (-not $entry.Color) { throw "Palette.xaml is missing a color for '$key'." }
    return [Windows.Media.ColorConverter]::ConvertFromString($entry.Color)
}

$accent = Get-ThemeColor 'AccentBrush'
$accentStrong = Get-ThemeColor 'AccentStrongBrush'
$tileLight = [Windows.Media.Color]::FromRgb(
    [byte][Math]::Min(255, [int]$accent.R + 18),
    [byte][Math]::Min(255, [int]$accent.G + 12),
    [byte][Math]::Min(255, [int]$accent.B + 8))

$tileBrush = [Windows.Media.LinearGradientBrush]::new()
$tileBrush.StartPoint = [Windows.Point]::new(0.15, 0)
$tileBrush.EndPoint = [Windows.Point]::new(0.85, 1)
$tileBrush.GradientStops.Add([Windows.Media.GradientStop]::new($tileLight, 0.0))
$tileBrush.GradientStops.Add([Windows.Media.GradientStop]::new($accent, 0.52))
$tileBrush.GradientStops.Add([Windows.Media.GradientStop]::new($accentStrong, 1.0))

$paperColor = [Windows.Media.ColorConverter]::ConvertFromString('#FFF6EB')
$paper = [Windows.Media.SolidColorBrush]::new($paperColor)
$paperSoft = [Windows.Media.SolidColorBrush]::new([Windows.Media.Color]::FromArgb(90, $paperColor.R, $paperColor.G, $paperColor.B))
$rimPen = [Windows.Media.Pen]::new([Windows.Media.SolidColorBrush]::new([Windows.Media.Color]::FromArgb(42, $paperColor.R, $paperColor.G, $paperColor.B)), 1.2)
$pull = [Windows.Media.SolidColorBrush]::new([Windows.Media.ColorConverter]::ConvertFromString('#F6D4B8'))

$shadeBrush = [Windows.Media.LinearGradientBrush]::new()
$shadeBrush.StartPoint = [Windows.Point]::new(0.5, 0)
$shadeBrush.EndPoint = [Windows.Point]::new(0.5, 1)
$shadeBrush.GradientStops.Add([Windows.Media.GradientStop]::new([Windows.Media.ColorConverter]::ConvertFromString('#FFFBF4'), 0.0))
$shadeBrush.GradientStops.Add([Windows.Media.GradientStop]::new([Windows.Media.ColorConverter]::ConvertFromString('#F7E2CC'), 1.0))

$lightBrush = [Windows.Media.LinearGradientBrush]::new()
$lightBrush.StartPoint = [Windows.Point]::new(0.5, 0)
$lightBrush.EndPoint = [Windows.Point]::new(0.5, 1)
$lightBrush.GradientStops.Add([Windows.Media.GradientStop]::new([Windows.Media.Color]::FromArgb(84, $paperColor.R, $paperColor.G, $paperColor.B), 0.0))
$lightBrush.GradientStops.Add([Windows.Media.GradientStop]::new([Windows.Media.Color]::FromArgb(24, $paperColor.R, $paperColor.G, $paperColor.B), 0.72))
$lightBrush.GradientStops.Add([Windows.Media.GradientStop]::new([Windows.Media.Color]::FromArgb(0, $paperColor.R, $paperColor.G, $paperColor.B), 1.0))

$shade = [Windows.Media.Geometry]::Parse('M23 15.5h18l5 12.5H18l5-12.5Z')
$light = [Windows.Media.Geometry]::Parse('M20.5 28h23l5.5 16.5h-34L20.5 28Z')
$stand = [Windows.Media.Geometry]::Parse('M32 28v17.2')
$pageBack = [Windows.Media.Geometry]::Parse('M17.5 48.2c4.8-1.6 9.6-1.8 14.5 0.4 4.9-2.2 9.7-2 14.5-0.4')
$page = [Windows.Media.Geometry]::Parse('M18.5 45.8c4.5-2.2 9-2.4 13.5 0 4.5-2.4 9-2.2 13.5 0')
$chain = [Windows.Media.Geometry]::Parse('M38 28v4.8')

function New-IconPen([double] $width, [Windows.Media.Brush] $brush = $paper) {
    $pen = [Windows.Media.Pen]::new($brush, $width)
    $pen.StartLineCap = [Windows.Media.PenLineCap]::Round
    $pen.EndLineCap = [Windows.Media.PenLineCap]::Round
    $pen.LineJoin = [Windows.Media.PenLineJoin]::Round
    return $pen
}

$shadePen = New-IconPen 2.1
$standPen = New-IconPen 2.4
$chainPen = New-IconPen 1.9
$pagePen = New-IconPen 2.7
$pageBackPen = New-IconPen 1.9 $paperSoft
$smallPagePen = New-IconPen 4.2

function Render-Icon([int] $size) {
    $visual = [Windows.Media.DrawingVisual]::new()
    $drawing = $visual.RenderOpen()
    $drawing.PushTransform([Windows.Media.ScaleTransform]::new($size / 64.0, $size / 64.0))
    $drawing.DrawRoundedRectangle($tileBrush, $null, [Windows.Rect]::new(3, 3, 58, 58), 15, 15)
    if ($size -ge 32) {
        $drawing.DrawRoundedRectangle($null, $rimPen, [Windows.Rect]::new(4.2, 4.2, 55.6, 55.6), 14, 14)
    }
    $drawing.DrawGeometry($lightBrush, $null, $light)
    $drawing.DrawGeometry($shadeBrush, $shadePen, $shade)
    $drawing.DrawGeometry($null, $standPen, $stand)
    if ($size -ge 32) {
        $drawing.DrawGeometry($null, $pageBackPen, $pageBack)
    }
    $drawing.DrawGeometry($null, $(if ($size -le 24) { $smallPagePen } else { $pagePen }), $page)
    $drawing.DrawGeometry($null, $chainPen, $chain)
    $drawing.DrawEllipse($pull, $null, [Windows.Point]::new(38, 34.8), 1.95, 1.95)
    $drawing.Pop()
    $drawing.Close()

    $bitmap = [Windows.Media.Imaging.RenderTargetBitmap]::new($size, $size, 96, 96, [Windows.Media.PixelFormats]::Pbgra32)
    $bitmap.Render($visual)
    $encoder = [Windows.Media.Imaging.PngBitmapEncoder]::new()
    $encoder.Frames.Add([Windows.Media.Imaging.BitmapFrame]::Create($bitmap))
    $memory = [IO.MemoryStream]::new()
    try {
        $encoder.Save($memory)
        return ,$memory.ToArray()
    }
    finally { $memory.Dispose() }
}

$frames = foreach ($size in 16, 20, 24, 28, 32, 48, 64, 128, 256) {
    [pscustomobject]@{ Size = $size; Png = (Render-Icon $size) }
}

$writer = [IO.BinaryWriter]::new([IO.File]::Create((Join-Path $assets 'app-icon.ico')))
try {
    $writer.Write([uint16]0)
    $writer.Write([uint16]1)
    $writer.Write([uint16]$frames.Count)
    $offset = 6 + 16 * $frames.Count
    foreach ($frame in $frames) {
        $dimension = [byte]($frame.Size % 256)
        $writer.Write($dimension)
        $writer.Write($dimension)
        $writer.Write([uint16]0)
        $writer.Write([uint16]1)
        $writer.Write([uint16]32)
        $writer.Write([uint32]$frame.Png.Length)
        $writer.Write([uint32]$offset)
        $offset += $frame.Png.Length
    }
    foreach ($frame in $frames) { $writer.Write([byte[]]$frame.Png) }
}
finally { $writer.Dispose() }
