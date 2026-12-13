using System.Windows;

namespace Yiye.Presentation;

internal static class PageLayout
{
    // Measure only the page below the toolbar, independent of the window frame and display scale.
    public static bool IsCompact(Size available) =>
        available.Height is > 0 and < 600 || available.Width is > 0 and < 996;
}
