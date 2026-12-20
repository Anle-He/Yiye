using System.Windows;
using System.Windows.Controls;

namespace Yiye.Controls;

/// <summary>Arranges ranked author book spines bottom-aligned and horizontally centered on a shelf.</summary>
public sealed class AuthorShelfPanel : Panel
{
    private const double Gap = 5;
    private const double Headroom = 26;

    protected override Size MeasureOverride(Size availableSize)
    {
        var width = double.IsFinite(availableSize.Width) ? availableSize.Width : 360;
        var height = double.IsFinite(availableSize.Height) ? availableSize.Height : 142;
        foreach (UIElement child in InternalChildren)
        {
            child.Measure(new Size(width, height));
        }
        return new Size(width, height);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        var widths = new List<double>();
        var totalWidth = 0d;
        var tallest = 0d;
        foreach (UIElement child in InternalChildren)
        {
            var w = Math.Min(child.DesiredSize.Width, finalSize.Width);
            var next = widths.Count == 0 ? w : totalWidth + Gap + w;
            if (widths.Count > 0 && next > finalSize.Width) break;
            if (w <= 0) break;
            widths.Add(w);
            totalWidth = next;
            tallest = Math.Max(tallest, child.DesiredSize.Height);
        }

        // The facing pages determine the shelf height. Keep the proportions and leave room for the hover lift.
        var scale = tallest > 0 ? Math.Max(1, (finalSize.Height - Headroom) / tallest) : 1;
        var x = Math.Max(0, (finalSize.Width - totalWidth) / 2);
        for (var index = 0; index < InternalChildren.Count; index++)
        {
            var child = InternalChildren[index];
            if (index < widths.Count)
            {
                var w = widths[index];
                var h = Math.Min(child.DesiredSize.Height * scale, finalSize.Height);
                child.Visibility = Visibility.Visible;
                child.Arrange(new Rect(x, Math.Max(0, finalSize.Height - h), w, h));
                x += w + Gap;
            }
            else
            {
                child.Visibility = Visibility.Hidden;
                child.Arrange(new Rect(0, 0, 0, 0));
            }
        }
        return finalSize;
    }
}
