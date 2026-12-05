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
$paper = Get-ThemeBrush 'SurfaceBrush'
$mark = [Windows.Media.GeometryGroup]::new()
$mark.FillRule = [Windows.Media.FillRule]::EvenOdd
$mark.Children.Add([Windows.Media.Geometry]::Parse(@'
M32,49 C31,49 30.4,48.5 30.1,47.8 C27.5,44 19.1,42.5 12.2,46
Q10.5,46.6 10.5,44.6 V20.8 Q10.5,18.8 12.6,18.8 H15 V16.2
Q15,15.3 16.5,15.2 C23.4,14.7 31.2,18.1 31.2,22.4 V45.5
C28.3,41.6 22.7,39.7 16.3,40.3 L15.1,42.4 C21.7,40.8 27.1,43.3 31.1,47
Q32,48.1 32.9,47 C36.9,43.3 42.3,40.8 48.9,42.4 L47.7,40.3
C41.3,39.7 35.7,41.6 32.8,45.5 V22.4 C32.8,18.1 40.6,14.7 47.5,15.2
Q49,15.3 49,16.2 V18.8 H51.4 Q53.5,18.8 53.5,20.8 V44.6
Q53.5,46.6 51.8,46 C44.9,42.5 36.5,44 33.9,47.8 C33.6,48.5 33,49 32,49 Z
'@))

foreach ($x in 12.1, 49.1) {
    foreach ($y in 20.4, 25.9, 31.4, 36.9) {
        $rect = [Windows.Rect]::new($x, $y, 2.8, 3.3)
        $mark.Children.Add([Windows.Media.RectangleGeometry]::new($rect, 0.7, 0.7))
    }
}

function Render-Icon([int] $size) {
    $visual = [Windows.Media.DrawingVisual]::new()
    $drawing = $visual.RenderOpen()
    $drawing.PushTransform([Windows.Media.ScaleTransform]::new($size / 64.0, $size / 64.0))
    $drawing.DrawRoundedRectangle($tile, $null, [Windows.Rect]::new(2.5, 2.5, 59, 59), 14, 14)
    $drawing.DrawGeometry($paper, $null, $mark)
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

$frames = foreach ($size in 16, 24, 32, 48, 64, 128, 256) {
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
