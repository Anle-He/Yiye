using System.Windows;

namespace Yiye.Presentation;

internal static class PageLayout
{
    // Measure only the page below the toolbar, independent of the window frame and display scale.
    public static bool IsCompact(Size available, double minWidth = 996, double minHeight = 600) =>
        (available.Height > 0 && available.Height < minHeight) || (available.Width > 0 && available.Width < minWidth);
}
