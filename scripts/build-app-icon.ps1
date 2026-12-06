$ErrorActionPreference = 'Stop'

Add-Type -AssemblyName WindowsBase, PresentationCore

$appRoot = Join-Path (Split-Path -Parent $PSScriptRoot) 'src\Yiye.App'
$assets = Join-Path $appRoot 'Assets'
[xml]$theme = Get-Content -LiteralPath (Join-Path $appRoot 'Themes\ApplicationTheme.xaml') -Raw -Encoding UTF8

function Get-ThemeBrush([string] $key) {
    $entry = $theme.SelectSingleNode("//*[@*[local-name()='Key']='$key']")
    $color = [Windows.Media.ColorConverter]::ConvertFromString($entry.Color)
    return [Windows.Media.SolidColorBrush]::new($color)
}

$tile = Get-ThemeBrush 'AccentBrush'
$paper = [Windows.Media.SolidColorBrush]::new([Windows.Media.ColorConverter]::ConvertFromString('#FFF6EB'))
$glow = $paper.Clone()
$glow.Opacity = 0.18
$pull = [Windows.Media.SolidColorBrush]::new([Windows.Media.ColorConverter]::ConvertFromString('#F4C9B3'))
$shade = [Windows.Media.Geometry]::Parse('M23 15.5h18l5 12.5H18l5-12.5Z')
$light = [Windows.Media.Geometry]::Parse('M21 28h22l4.5 14h-31L21 28Z')
$stand = [Windows.Media.Geometry]::Parse('M32 28v17.5')
$page = [Windows.Media.Geometry]::Parse('M18.5 46.5c4.5-2 9-2.2 13.5 0 4.5-2.2 9-2 13.5 0')
$chain = [Windows.Media.Geometry]::Parse('M38 28v4.5')

function New-IconPen([double] $width) {
    $pen = [Windows.Media.Pen]::new($paper, $width)
    $pen.StartLineCap = [Windows.Media.PenLineCap]::Round
    $pen.EndLineCap = [Windows.Media.PenLineCap]::Round
    $pen.LineJoin = [Windows.Media.PenLineJoin]::Round
    return $pen
}

$shadePen = New-IconPen 2.2
$standPen = New-IconPen 2.4
$chainPen = New-IconPen 2.0
$pagePen = New-IconPen 2.6
$smallPagePen = New-IconPen 4.2

function Render-Icon([int] $size) {
    $visual = [Windows.Media.DrawingVisual]::new()
    $drawing = $visual.RenderOpen()
    $drawing.PushTransform([Windows.Media.ScaleTransform]::new($size / 64.0, $size / 64.0))
    $drawing.DrawRoundedRectangle($tile, $null, [Windows.Rect]::new(3, 3, 58, 58), 15, 15)
    $drawing.DrawGeometry($paper, $shadePen, $shade)
    $drawing.DrawGeometry($glow, $null, $light)
    $drawing.DrawGeometry($null, $standPen, $stand)
    $drawing.DrawGeometry($null, $(if ($size -le 24) { $smallPagePen } else { $pagePen }), $page)
    $drawing.DrawGeometry($null, $chainPen, $chain)
    $drawing.DrawEllipse($pull, $null, [Windows.Point]::new(38, 34.5), 1.8, 1.8)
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
