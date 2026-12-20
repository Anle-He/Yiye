using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using Yiye.Presentation;

namespace Yiye.Controls;

/// <summary>Arrange a single page of work or month buttons, keeping matching tiles across filters.</summary>
public sealed class LibraryShelfPanel : Panel
{
    // A work is a single action. Its accessible name, type and description carry the
    // visible text, so don't publish the decorative parts again as separate controls.
    private sealed class WorkButton : Button
    {
        protected override AutomationPeer OnCreateAutomationPeer() => new WorkButtonPeer(this);

        private sealed class WorkButtonPeer(WorkButton owner) : ButtonAutomationPeer(owner)
        {
            protected override List<AutomationPeer> GetChildrenCore() => [];
        }
    }

    private readonly List<Button> _visible = [];
    private double _rowHeight;

    public static readonly DependencyProperty MinimumTileWidthProperty = DependencyProperty.Register(
        nameof(MinimumTileWidth), typeof(double), typeof(LibraryShelfPanel),
        new FrameworkPropertyMetadata(180d, FrameworkPropertyMetadataOptions.AffectsMeasure),
        value => value is double width && double.IsFinite(width) && width > 0);
    public double MinimumTileWidth
    {
        get => (double)GetValue(MinimumTileWidthProperty);
        set => SetValue(MinimumTileWidthProperty, value);
    }

    public static readonly DependencyProperty IsMixedProperty = DependencyProperty.Register(
        nameof(IsMixed), typeof(bool), typeof(LibraryShelfPanel));
    public bool IsMixed
    {
        get => (bool)GetValue(IsMixedProperty);
        set => SetValue(IsMixedProperty, value);
    }

    public Style? TileStyle { get; set; }
    public DataTemplate? TileTemplate { get; set; }

    internal void ShowPage<T>(IReadOnlyList<T> page, int capacity, Func<T, string> key) where T : class
    {
        if (capacity == 0)
        {
            if (Children.Count == 0) return;
            _visible.Clear();
            Children.Clear();
            return;
        }

        // Reserve matches before recycling any button, even when the sort order changes.
        var byKey = Children.Cast<Button>().ToDictionary(tile => key((T)tile.Content));
        var wanted = page.Select(key).ToHashSet();
        var spare = new Queue<Button>(byKey.Where(pair => !wanted.Contains(pair.Key)).Select(pair => pair.Value));
        _visible.Clear();
        foreach (var item in page)
        {
            if (!byKey.TryGetValue(key(item), out var tile) && !spare.TryDequeue(out tile))
            {
                tile = item is WorkCard ? new WorkButton() : new Button();
                tile.DataContext = tile.Content = item;
                tile.Style = TileStyle;
                tile.ContentTemplate = TileTemplate;
                Children.Add(tile);
            }
            else if (!Equals(tile.Content, item))
            {
                tile.DataContext = item;
                tile.Content = item;
            }

            // Keep keyboard navigation and visual-tree order aligned with the grid.
            tile.IsEnabled = true;
            tile.Visibility = Visibility.Visible;
            tile.TabIndex = _visible.Count;
            SetZIndex(tile, _visible.Count);
            _visible.Add(tile);
        }

        // The cache is bounded by the current viewport, even after shrinking the window.
        foreach (var tile in spare)
        {
            if (Children.Count > capacity) Children.Remove(tile);
            else
            {
                tile.Visibility = Visibility.Collapsed;
                tile.IsEnabled = false;
            }
        }
        InvalidateMeasure();
    }

    internal void DiscardHiddenTiles()
    {
        for (var index = Children.Count - 1; index >= 0; index--)
            if (Children[index].Visibility == Visibility.Collapsed) Children.RemoveAt(index);
    }

    internal void FocusTile(int index)
    {
        if (index >= 0 && index < _visible.Count) _visible[index].Focus();
    }

    private int Columns(double width) => ShelfPagination.Columns(width, MinimumTileWidth);

    protected override Size MeasureOverride(Size availableSize)
    {
        var width = double.IsFinite(availableSize.Width) ? availableSize.Width : MinimumTileWidth;
        var columns = Columns(width);
        _rowHeight = 0;
        foreach (var tile in _visible)
        {
            tile.Measure(new Size(width / columns, double.PositiveInfinity));
            _rowHeight = Math.Max(_rowHeight, tile.DesiredSize.Height);
        }
        return new Size(width, Math.Ceiling((double)_visible.Count / columns) * _rowHeight);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        var columns = Columns(finalSize.Width);
        var width = finalSize.Width / columns;
        for (var index = 0; index < _visible.Count; index++)
            _visible[index].Arrange(new Rect(index % columns * width,
                index / columns * _rowHeight, width, _rowHeight));
        return finalSize;
    }
}
