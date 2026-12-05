using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;

namespace Yiye.Presentation;

internal static class WindowPalette
{
    private const uint DefaultColor = 0xFFFFFFFF;

    public static void Register()
    {
        if (OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22000))
            EventManager.RegisterClassHandler(typeof(Window), FrameworkElement.LoadedEvent, new RoutedEventHandler(WindowLoaded));
    }

    private static void WindowLoaded(object sender, RoutedEventArgs e)
    {
        if (sender is not Window window || !ReferenceEquals(e.OriginalSource, window)) return;

        window.Activated -= Apply;
        window.Deactivated -= Apply;
        window.Activated += Apply;
        window.Deactivated += Apply;
        Apply(window, EventArgs.Empty);
    }

    private static void Apply(object? sender, EventArgs e)
    {
        if (sender is not Window window) return;
        var handle = new WindowInteropHelper(window).Handle;
        if (handle == IntPtr.Zero) return;

        SetColor(handle, Attribute.CaptionColor, GetColor(window, "PageBrush"));
        SetColor(handle, Attribute.TextColor, GetColor(window, "TextBrush"));
        SetColor(handle, Attribute.BorderColor, GetColor(window, window.IsActive ? "WindowBorderBrush" : "DividerBrush"));
    }

    private static uint GetColor(Window window, string key)
    {
        if (SystemParameters.HighContrast || window.TryFindResource(key) is not SolidColorBrush brush)
            return DefaultColor;

        var color = brush.Color;
        return (uint)(color.R | color.G << 8 | color.B << 16);
    }

    private static void SetColor(IntPtr window, Attribute attribute, uint color) =>
        _ = DwmSetWindowAttribute(window, attribute, in color, sizeof(uint));

    private enum Attribute : uint
    {
        BorderColor = 34,
        CaptionColor = 35,
        TextColor = 36
    }

    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("dwmapi.dll", ExactSpelling = true)]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, Attribute attribute, in uint value, uint size);
}
