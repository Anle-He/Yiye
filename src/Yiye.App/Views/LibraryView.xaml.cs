using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Yiye.Controls;
using Yiye.Converters;
using Yiye.Models;
using Yiye.Presentation;

namespace Yiye.Views;

public partial class LibraryView : UserControl
{
    private const int StartupCoverLimit = 16;
    private const int ShelfCoverBudget = 16 * 1024 * 1024;
    private IReadOnlyList<MediaWork> _works = [];
    private bool _refreshing;
    private int _rememberedPageIndex;
    private int _monthOverviewPageIndex;
    private int _monthPageSize = 1;
    private long _lastWheelPageTick;
    private readonly CoverMotion _coverMotion = new();
    private readonly ShelfPagination _workPages = new();
    private readonly List<BitmapSource> _startupCovers = [];
    private List<BitmapSource> _filterCovers = [];
    private CancellationTokenSource? _startupCoverPreload;
    private bool _startupCoversConsumed;
    private TagChoice[] _bookTags = [];
    private TagChoice[] _screenTags = [];

    public bool IsMonthView { get; private set; }
    public int PageIndex { get; private set; }
    public int PageCount { get; private set; } = 1;
    public string ReturnLabel => Selection.ExpandedMonthKey is { } key && LibraryMonths.FirstOrDefault(month => month.Key == key) is { } month
        ? $"返回 {month.Label}" : "返回作品库";
    public LibrarySelection Selection { get; } = new();
    private IReadOnlyList<LibraryMonth>? _months;
    public IReadOnlyList<WorkCard> VisibleWorks { get; private set; } = [];
    public IReadOnlyList<LibraryMonth> LibraryMonths => _months ??= LibraryMonth.Group(VisibleWorks);
    public IReadOnlyList<WorkCard> ExpandedMonthWorks { get; private set; } = [];
    public IReadOnlyList<WorkCard> PageWorks { get; private set; } = [];
    public IReadOnlyList<LibraryMonth> PageMonths { get; private set; } = [];
    public event Action<string>? WorkRequested;
    public event Action? AddWorkRequested;
    public event Action? ClearFilterRequested;

    private bool IsMonthOverview => IsMonthView && Selection.ExpandedMonthKey is null;
    private IReadOnlyList<WorkCard> CurrentWorks => IsMonthView && Selection.ExpandedMonthKey is not null
        ? ExpandedMonthWorks : VisibleWorks;

    public LibraryView()
    {
        InitializeComponent();
        DataContext = this;
        IsVisibleChanged += (_, args) =>
        {
            if (args.NewValue is not true)
            {
                _filterCovers.Clear();
                return;
            }
            if (_startupCoversConsumed) return;
            StopStartupCoverPreload();
            // Let the visible tiles take their references through the cache first.
            _ = Dispatcher.InvokeAsync(_startupCovers.Clear, DispatcherPriority.ContextIdle);
        };
        Unloaded += (_, _) =>
        {
            _coverMotion.Cancel();
            StopStartupCoverPreload();
            _startupCovers.Clear();
        };
        SizeChanged += (_, e) =>
        {
            _coverMotion.Cancel();
            // Reserve a full row beneath the month header, even with many tags.
            TagFilterScroll.MaxHeight = PageLayout.IsCompact(e.NewSize) ? 76 : 114;
        };
    }

    public void SetWorks(IReadOnlyList<MediaWork> works)
    {
        _filterCovers.Clear();
        _works = works;
        ApplyFilters();
        WorkList.DiscardHiddenTiles();
        MonthList.DiscardHiddenTiles();
    }

    internal async Task PrepareStartupTilesAsync(Func<bool> onHome)
    {
        // Expand one first-page template at a time. Defer final sizing to the real viewport.
        var page = PageWorks;
        foreach (var tile in WorkList.Children.OfType<Button>().ToArray())
        {
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            if (!onHome() || !ReferenceEquals(page, PageWorks)) return;
            tile.Measure(new Size(WorkList.MinimumTileWidth, double.PositiveInfinity));
        }
    }

    internal async Task PrepareStartupCoversAsync()
    {
        if (_startupCoversConsumed || _startupCoverPreload is not null) return;

        var paths = PageWorks.Select(work => work.PrimaryCoverPath).OfType<string>()
            .Where(path => !string.IsNullOrWhiteSpace(path)).Distinct(StringComparer.OrdinalIgnoreCase)
            .Take(StartupCoverLimit).ToArray();
        var remainingBytes = (long)ShelfCoverBudget;
        using var preload = new CancellationTokenSource();
        _startupCoverPreload = preload;
        try
        {
            foreach (var path in paths)
            {
                await Dispatcher.Yield(DispatcherPriority.ContextIdle);
                if (!IsLoaded || preload.IsCancellationRequested) return;

                var cover = await CoverImageConverter.LoadShelfAsync(path, CoverImageConverter.ShelfDecodePixelWidth, preload.Token);
                if (preload.IsCancellationRequested) return;
                if (cover is not BitmapSource bitmap) continue;

                var bytes = (long)bitmap.PixelWidth * bitmap.PixelHeight * 4;
                if (bytes > remainingBytes) break;
                _startupCovers.Add(bitmap);
                remainingBytes -= bytes;
            }
        }
        catch (OperationCanceledException) when (preload.IsCancellationRequested) { }
        finally { _startupCoverPreload = null; }
    }

    private void StopStartupCoverPreload()
    {
        _startupCoversConsumed = true;
        _startupCoverPreload?.Cancel();
    }

    private IEnumerable<BitmapSource> CachedPageCovers() =>
        PageWorks.Concat(PageMonths.SelectMany(month => month.PreviewCards).Select(card => card.Work))
            .Select(work => work.PrimaryCoverPath).OfType<string>()
            .Select(path => CoverImageConverter.FindCached(path, CoverImageConverter.ShelfDecodePixelWidth))
            .OfType<BitmapSource>();

    // A full page or a month deck can rebind a tile to a different cover. Only hold
    // decoded images displaced by the filter; the new page keeps its own references.
    private void RetainDisplacedCovers(IEnumerable<BitmapSource> previous)
    {
        var retained = new List<BitmapSource>();
        long remaining = ShelfCoverBudget;
        foreach (var bitmap in previous.Concat(_filterCovers).Except(CachedPageCovers()))
        {
            var bytes = (long)bitmap.PixelWidth * bitmap.PixelHeight * 4;
            if (bytes > remaining) continue;
            retained.Add(bitmap);
            remaining -= bytes;
        }
        _filterCovers = retained;
    }

    public void SetMonthView(bool monthView)
    {
        _filterCovers.Clear();
        IsMonthView = monthView;
        Selection.Expand(null);
        ResetPagingAndApplyFilters();
    }

    public void SetFilter(string kind, string query, bool exactAuthor = false)
    {
        var changingCategory = IsVisible && kind != Selection.Kind;
        var previous = changingCategory && (IsMonthOverview || _works.Count > _workPages.Capacity)
            ? CachedPageCovers().ToArray() : null;
        Selection.SetFilter(kind, query, exactAuthor);
        ResetPagingAndApplyFilters();
        if (previous is not null) RetainDisplacedCovers(previous);
    }

    public void SetTagCatalog(IReadOnlyList<TagSummary> catalog)
    {
        var active = catalog.Where(item => item.WorkCount > 0).Select(item => item.Tag).ToArray();
        Selection.RetainTags(active);
        _bookTags = active.Where(tag => tag.Kind == "book").Select(tag => new TagChoice(tag)).ToArray();
        _screenTags = active.Where(tag => tag.Kind == "screen").Select(tag => new TagChoice(tag)).ToArray();
        static IEnumerable<object> Groups(TagChoice[] choices) => choices
            .GroupBy(choice => choice.Tag.ParentId ?? choice.Tag.Id)
            .Select(group => new { Root = group.First(), Children = group.Skip(1).ToArray() });
        BookTagChoices.ItemsSource = Groups(_bookTags);
        ScreenTagChoices.ItemsSource = Groups(_screenTags);
        RefreshTagFilter();
    }

    public void OpenTagFilter(WorkTag tag)
    {
        Selection.ClearTags();
        Selection.SetFilter(tag.Kind, string.Empty);
        Selection.ToggleTag(tag);
        TagFilterToggle.IsChecked = true;
        ResetPagingAndApplyFilters();
    }

    public void ClearFilters()
    {
        Selection.ClearTags();
        SetFilter("all", string.Empty);
    }

    private void TagFilterToggle_Click(object sender, RoutedEventArgs e) => RefreshTagFilter();

    private void ToggleTag_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not ToggleButton { Tag: WorkTag tag }) return;
        Selection.ToggleTag(tag);
        ResetPagingAndApplyFilters();
    }

    private void ClearTags_Click(object sender, RoutedEventArgs e)
    {
        Selection.ClearTags();
        ResetPagingAndApplyFilters();
    }

    private void ResetPagingAndApplyFilters()
    {
        PageIndex = 0;
        _monthOverviewPageIndex = 0;
        ApplyFilters();
    }

    private void RefreshTagFilter()
    {
        var hasBookTags = Selection.Kind != "screen" && _bookTags.Length > 0;
        var hasScreenTags = Selection.Kind != "book" && _screenTags.Length > 0;
        var available = hasBookTags || hasScreenTags;
        BookTagGroup.Visibility = hasBookTags ? Visibility.Visible : Visibility.Collapsed;
        ScreenTagGroup.Visibility = hasScreenTags ? Visibility.Visible : Visibility.Collapsed;
        TagFilterToggle.IsEnabled = available;
        if (!available) TagFilterToggle.IsChecked = false;
        TagFilterBar.Visibility = TagFilterToggle.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        var selected = new List<WorkTag>();
        foreach (var choice in _bookTags.Concat(_screenTags))
        {
            choice.SetSelected(Selection.SelectedTagIds.Contains(choice.Tag.Id));
            if (choice.IsSelected) selected.Add(choice.Tag);
        }
        var count = selected.Count;
        var single = count == 1 && TagFilterToggle.IsChecked != true;
        TagFilterIcon.Visibility = single ? Visibility.Collapsed : Visibility.Visible;
        TagFilterSeal.Visibility = single ? Visibility.Visible : Visibility.Collapsed;
        TagFilterSeal.Tag = single ? selected[0].Seal : null;
        TagFilterLabel.Text = count switch
        {
            0 => "标签",
            1 when single => selected[0].Name,
            _ => $"标签（{count}）"
        };
        var description = !available ? "暂无可筛选的标签，可在作品详情页添加"
            : count == 0 ? "按标签筛选作品" : $"已选标签 {string.Join("、", selected.Select(tag => tag.Name))}";
        AutomationProperties.SetName(TagFilterToggle, description);
        Selector.SetIsSelected(TagFilterToggle, count > 0);
        TagFilterToggle.ToolTip = description;
        ClearTagsButton.IsEnabled = count > 0;
    }

    private void ApplyFilters()
    {
        _coverMotion.Cancel();
        VisibleWorks = Selection.Filter(_works, showTagStandings: !IsMonthView);
        _months = null;
        RefreshTagFilter();
        RefreshMonths();
        LibraryCountText.Text = VisibleWorks.Count == 0 ? string.Empty : $"{VisibleWorks.Count} 部作品";
        var kind = Selection.Kind;
        EmptyTitle.Text = _works.Count == 0 ? "还没有作品"
            : kind != "all" && Selection.Query.Length == 0 && Selection.SelectedTagIds.Count == 0
                ? (kind == "book" ? "还没有书籍" : "还没有影视")
            : "没有找到匹配的作品";
        EmptyAddWorkButton.Visibility = _works.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        EmptyClearFilterButton.Visibility = _works.Count > 0 && VisibleWorks.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        foreach (var button in new[] { AllFilterButton, BookFilterButton, ScreenFilterButton })
            Selector.SetIsSelected(button, Equals(button.Tag, Selection.Kind));
        foreach (var button in new[] { RecentSortButton, RatingSortButton })
            Selector.SetIsSelected(button, Equals(button.Tag, Selection.SortOrder));
    }

    public void RefreshMonths()
    {
        _refreshing = true;
        try
        {
            var expanded = IsMonthView && Selection.ExpandedMonthKey is { } key
                ? LibraryMonths.FirstOrDefault(month => month.Key == key) : null;
            ExpandedMonthWorks = expanded?.Works ?? [];
            if (expanded is null) Selection.Expand(null);
            if (expanded is not null) _filterCovers.Clear();
            _workPages.SetItems(IsMonthOverview ? [] : CurrentWorks);
            MonthBackButton.Visibility = expanded is null ? Visibility.Collapsed : Visibility.Visible;
            RegularWorksHeader.Visibility = expanded is null ? Visibility.Collapsed : Visibility.Visible;
            LibraryMonthHeading.Text = expanded is null ? string.Empty : $"{expanded.Label}（{expanded.CountLabel}）";
            Selector.SetIsSelected(CoverViewButton, !IsMonthView);
            Selector.SetIsSelected(MonthViewButton, IsMonthView);
            SortPanel.Visibility = IsMonthView ? Visibility.Collapsed : Visibility.Visible;
        }
        finally { _refreshing = false; }
        RebuildPages();
    }

    private void RebuildPages(bool keepFirstWork = false)
    {
        var firstWorkId = keepFirstWork ? PageWorks.FirstOrDefault()?.Id : null;
        var width = PageViewport.ActualWidth > 0 ? PageViewport.ActualWidth : 1100;
        var height = PageViewport.ActualHeight > 0 ? PageViewport.ActualHeight : 530;
        if (IsMonthOverview)
        {
            var nextPageSize = ShelfPagination.MonthsPerPage(width, height);
            if (keepFirstWork && nextPageSize == _monthPageSize) return;
            if (keepFirstWork) PageIndex = PageIndex * _monthPageSize / nextPageSize;
            _monthPageSize = nextPageSize;
            PageCount = Math.Max(1, (LibraryMonths.Count + _monthPageSize - 1) / _monthPageSize);
        }
        else
        {
            var padding = ShelfSurface.Padding;
            var border = ShelfSurface.BorderThickness;
            var shelfWidth = width - padding.Left - padding.Right - border.Left - border.Right;
            var shelfHeight = height - padding.Top - padding.Bottom - border.Top - border.Bottom;
            if (!_workPages.Resize(shelfWidth, shelfHeight) && keepFirstWork) return;
            PageCount = _workPages.Count;
            if (firstWorkId is not null)
            {
                var containingPage = _workPages.PageOf(firstWorkId);
                if (containingPage >= 0) PageIndex = containingPage;
            }
        }
        PageIndex = Math.Clamp(PageIndex, 0, PageCount - 1);
        ShowCurrentPage();
    }

    public void SetPage(int pageIndex)
    {
        _coverMotion.Cancel();
        PageIndex = Math.Clamp(pageIndex, 0, PageCount - 1);
        ShowCurrentPage();
    }

    public void NextPage() => SetPage(PageIndex + 1);
    public void PreviousPage() => SetPage(PageIndex - 1);

    private void ShowCurrentPage()
    {
        _refreshing = true;
        try
        {
            PageWorks = IsMonthOverview ? [] : _workPages[PageIndex];
            PageMonths = IsMonthOverview ? LibraryMonths.Skip(PageIndex * _monthPageSize).Take(_monthPageSize).ToArray() : [];
            WorkList.ShowPage(PageWorks, _workPages.Capacity, work => work.Id);
            MonthList.ShowPage(PageMonths, IsMonthOverview ? _monthPageSize : 0, month => month.Key);
            MonthOverview.Visibility = IsMonthOverview && PageMonths.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
            WorkList.Visibility = !IsMonthOverview && PageWorks.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
            EmptyState.Visibility = VisibleWorks.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            LibraryPager.Visibility = PageCount > 1 ? Visibility.Visible : Visibility.Hidden;
            PreviousPageButton.IsEnabled = PageIndex > 0;
            NextPageButton.IsEnabled = PageIndex + 1 < PageCount;
            PageIndicatorText.Text = $"{PageIndex + 1} / {PageCount}";
        }
        finally { _refreshing = false; }
    }

    private void PageViewport_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (!_refreshing && e.NewSize.Width > 0 && e.NewSize.Height > 0)
        {
            _coverMotion.Cancel();
            RebuildPages(keepFirstWork: true);
        }
    }

    public void OpenMonth(string key)
    {
        _coverMotion.Cancel();
        if (!IsMonthView) SetMonthView(true);
        var first = LibraryMonths.FirstOrDefault(month => month.Key == key)?.Works.FirstOrDefault();
        var image = first is null ? null : CoverMotion.Find(MonthList, first.Id);
        var from = CoverMotion.Bounds(image, MonthTransitionLayer);
        _monthOverviewPageIndex = IsMonthOverview ? PageIndex : 0;
        Selection.Expand(key);
        PageIndex = 0;
        RefreshMonths();
        WorkList.UpdateLayout();
        MonthBackButton.Focus();
        if (first is not null)
            _coverMotion.Play(MonthTransitionLayer, from, CoverMotion.Find(WorkList, first.Id), image?.Source);
    }

    public void RememberPosition()
    {
        _coverMotion.Cancel();
        _rememberedPageIndex = PageIndex;
    }

    public void RestorePosition(string workId)
    {
        var containingPage = _workPages.PageOf(workId);
        SetPage(containingPage >= 0 ? containingPage : _rememberedPageIndex);
        WorkList.UpdateLayout();
        WorkList.FocusTile(PageWorks.ToList().FindIndex(work => work.Id == workId));
    }

    private void CloseLibraryMonth_Click(object sender, RoutedEventArgs e)
    {
        _coverMotion.Cancel();
        var first = PageWorks.FirstOrDefault();
        var image = first is null ? null : CoverMotion.Find(WorkList, first.Id);
        var from = CoverMotion.Bounds(image, MonthTransitionLayer);
        var key = Selection.ExpandedMonthKey;
        Selection.Expand(null);
        PageIndex = _monthOverviewPageIndex;
        RefreshMonths();
        var monthIndex = LibraryMonths.ToList().FindIndex(month => month.Key == key);
        if (monthIndex >= 0) SetPage(monthIndex / _monthPageSize);
        MonthOverview.UpdateLayout();
        MonthList.FocusTile(PageMonths.ToList().FindIndex(month => month.Key == key));
        if (first is not null)
            _coverMotion.Play(MonthTransitionLayer, from, CoverMotion.Find(MonthList, first.Id), image?.Source);
    }

    private void PreviousPage_Click(object sender, RoutedEventArgs e) => PreviousPage();
    private void NextPage_Click(object sender, RoutedEventArgs e) => NextPage();
    private void ShelfTile_Click(object sender, RoutedEventArgs e)
    {
        if (e.OriginalSource is not Button { IsEnabled: true, Visibility: Visibility.Visible } tile) return;
        if (tile.Content is WorkCard work) WorkRequested?.Invoke(work.Id);
        else if (tile.Content is LibraryMonth month) OpenMonth(month.Key);
    }
    private void Filter_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string kind } && (kind != Selection.Kind || PageIndex != 0))
            SetFilter(kind, Selection.Query, kind == Selection.Kind && Selection.ExactAuthor);
    }
    private void Sort_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string sortOrder } || Selection.SortOrder == sortOrder) return;
        Selection.SetSortOrder(sortOrder);
        ResetPagingAndApplyFilters();
    }
    private void ViewMode_Click(object sender, RoutedEventArgs e)
    { if (sender is Button { Tag: string mode }) SetMonthView(mode == "months"); }
    private void PageViewport_PreviewMouseWheel(object sender, MouseWheelEventArgs e)
    {
        if (PageCount <= 1 || e.Delta == 0) return;
        var now = Environment.TickCount64;
        if (now - _lastWheelPageTick < 180)
        {
            e.Handled = true;
            return;
        }
        _lastWheelPageTick = now;
        if (e.Delta < 0 && PageIndex + 1 < PageCount) NextPage();
        else if (e.Delta > 0 && PageIndex > 0) PreviousPage();
        e.Handled = true;
    }
    private void LibraryPane_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (PageCount <= 1) return;
        if (e.Key == Key.PageDown && PageIndex + 1 < PageCount) { NextPage(); e.Handled = true; }
        else if (e.Key == Key.PageUp && PageIndex > 0) { PreviousPage(); e.Handled = true; }
    }
    private void EmptyAddWork_Click(object sender, RoutedEventArgs e) => AddWorkRequested?.Invoke();
    private void EmptyClearFilter_Click(object sender, RoutedEventArgs e) => ClearFilterRequested?.Invoke();
}
