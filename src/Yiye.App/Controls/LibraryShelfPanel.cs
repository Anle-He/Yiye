using System.Windows;
using System.Windows.Controls;
using Yiye.Presentation;

namespace Yiye.Controls;

/// <summary>Fits equal-width cover tiles to the available shelf width.</summary>
public sealed class LibraryShelfPanel : Panel
{
    public static readonly DependencyProperty MinimumTileWidthProperty = DependencyProperty.Register(
        nameof(MinimumTileWidth), typeof(double), typeof(LibraryShelfPanel),
        new FrameworkPropertyMetadata(180d, FrameworkPropertyMetadataOptions.AffectsMeasure),
        value => value is double width && double.IsFinite(width) && width > 0);
    public double MinimumTileWidth
    {
        get => (double)GetValue(MinimumTileWidthProperty);
        set => SetValue(MinimumTileWidthProperty, value);
    }
    private double _rowHeight;

    public static readonly DependencyProperty IsMixedProperty = DependencyProperty.Register(
        nameof(IsMixed), typeof(bool), typeof(LibraryShelfPanel));
    public bool IsMixed
    {
        get => (bool)GetValue(IsMixedProperty);
        set => SetValue(IsMixedProperty, value);
    }

    private int Columns(double width) => ShelfPagination.Columns(width, MinimumTileWidth);

    protected override Size MeasureOverride(Size availableSize)
    {
        var width = double.IsFinite(availableSize.Width) ? availableSize.Width : MinimumTileWidth;
        var columns = Columns(width);
        _rowHeight = 0;
        foreach (UIElement child in InternalChildren)
        {
            child.Measure(new Size(width / columns, double.PositiveInfinity));
            _rowHeight = Math.Max(_rowHeight, child.DesiredSize.Height);
        }
        return new Size(width, Math.Ceiling((double)InternalChildren.Count / columns) * _rowHeight);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        var columns = Columns(finalSize.Width);
        var width = finalSize.Width / columns;
        for (var index = 0; index < InternalChildren.Count; index++)
            InternalChildren[index].Arrange(new Rect(index % columns * width,
                index / columns * _rowHeight, width, _rowHeight));
        return finalSize;
    }
}
