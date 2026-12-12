using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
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
    private const double WorkTileWidth = 118;
    private const double WorkRowHeight = 208;
    private const double WorkGroupOverhead = 64;
    private const double MonthTileWidth = 220;
    private const double MonthRowHeight = 232;
    private const int StartupCoverLimit = 16;
    private const int StartupCoverBudget = 16 * 1024 * 1024;
    private IReadOnlyList<MediaWork> _works = [];
    private bool _refreshing;
    private int _rememberedPageIndex;
    private int _monthOverviewPageIndex;
    private int _monthPageSize = 1;
    private long _lastWheelPageTick;
    private readonly CoverMotion _coverMotion = new();
    private readonly ListCollectionView _pageWorksView;
    private readonly List<IReadOnlyList<WorkCard>> _workPages = [];
    private readonly List<BitmapSource> _startupCovers = [];
    private CancellationTokenSource? _startupCoverPreload;
    private bool _startupCoversConsumed;
    private TagFilterChoice[] _bookTags = [];
    private TagFilterChoice[] _screenTags = [];

    public bool IsMonthView { get; private set; }
    public int PageIndex { get; private set; }
    public int PageCount { get; private set; } = 1;
    public string ReturnLabel => Selection.ExpandedMonthKey is { } key && LibraryMonths.FirstOrDefault(month => month.Key == key) is { } month
        ? $"返回 {month.Label}" : "返回作品库";
    public LibrarySelection Selection { get; } = new();
    public ObservableCollection<WorkCard> VisibleWorks { get; } = [];
    public ObservableCollection<LibraryMonth> LibraryMonths { get; } = [];
    public ObservableCollection<WorkCard> ExpandedMonthWorks { get; } = [];
    public ObservableCollection<WorkCard> PageWorks { get; } = [];
    public ObservableCollection<LibraryMonth> PageMonths { get; } = [];
    public event Action<string>? WorkRequested;
    public event Action? AddWorkRequested;
    public event Action? ClearFilterRequested;

    private bool IsMonthOverview => IsMonthView && Selection.ExpandedMonthKey is null;
    private IReadOnlyList<WorkCard> CurrentWorks => IsMonthView && Selection.ExpandedMonthKey is not null
        ? ExpandedMonthWorks : VisibleWorks;

    public LibraryView()
    {
        InitializeComponent();
        _pageWorksView = new ListCollectionView(PageWorks);
        var grouping = new PropertyGroupDescription(nameof(WorkCard.KindLabel));
        grouping.GroupNames.Add("书籍");
        grouping.GroupNames.Add("影视");
        _pageWorksView.GroupDescriptions.Add(grouping);
        WorkList.ItemsSource = _pageWorksView;
        DataContext = this;
        IsVisibleChanged += (_, args) =>
        {
            if (args.NewValue is not true || _startupCoversConsumed) return;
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
        SizeChanged += (_, _) => _coverMotion.Cancel();
    }

    public void SetWorks(IReadOnlyList<MediaWork> works)
    {
        _works = works;
        ApplyFilters();
    }

    internal async Task PrepareStartupCoversAsync()
    {
        if (_startupCoversConsumed || _startupCoverPreload is not null) return;

        var paths = PageWorks.Select(work => work.PrimaryCoverPath).OfType<string>()
            .Where(path => !string.IsNullOrWhiteSpace(path)).Distinct(StringComparer.OrdinalIgnoreCase)
            .Take(StartupCoverLimit).ToArray();
        var remainingBytes = (long)StartupCoverBudget;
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

    public void SetMonthView(bool monthView)
    {
        _coverMotion.Cancel();
        IsMonthView = monthView;
        Selection.Expand(null);
        PageIndex = 0;
        _monthOverviewPageIndex = 0;
        ApplyFilters();
    }

    public void SetFilter(string kind, string query)
    {
        Selection.SetFilter(kind, query);
        PageIndex = 0;
        _monthOverviewPageIndex = 0;
        ApplyFilters();
    }

    public void SetTagCatalog(IReadOnlyList<TagSummary> catalog)
    {
        var active = catalog.Where(item => item.WorkCount > 0).Select(item => item.Tag).ToArray();
        Selection.RetainTags(active.Select(tag => tag.Id));
        _bookTags = active.Where(tag => tag.Kind == "book").Select(tag => new TagFilterChoice(tag)).ToArray();
        _screenTags = active.Where(tag => tag.Kind == "screen").Select(tag => new TagFilterChoice(tag)).ToArray();
        BookTagChoices.ItemsSource = _bookTags;
        ScreenTagChoices.ItemsSource = _screenTags;
        RefreshTagFilter();
    }

    public void OpenTagFilter(WorkTag tag)
    {
        Selection.ClearTags();
        Selection.SetFilter(tag.Kind, string.Empty);
        Selection.ToggleTag(tag);
        TagFilterToggle.IsChecked = true;
        ApplyTagSelection();
    }

    public void ClearFilters()
    {
        Selection.ClearTags();
        SetFilter("all", string.Empty);
    }

    private void TagFilterToggle_Click(object sender, RoutedEventArgs e) => RefreshTagFilter();

    private void ToggleTag_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not System.Windows.Controls.Primitives.ToggleButton { Tag: WorkTag tag }) return;
        Selection.ToggleTag(tag);
        ApplyTagSelection();
    }

    private void ClearTags_Click(object sender, RoutedEventArgs e)
    {
        Selection.ClearTags();
        ApplyTagSelection();
    }

    private void ApplyTagSelection()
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
        TagFilterToggle.Visibility = available ? Visibility.Visible : Visibility.Collapsed;
        TagFilterBar.Visibility = available && TagFilterToggle.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        var count = Selection.SelectedTagIds.Count;
        TagFilterToggle.Content = count == 0 ? "标签" : $"标签（{count}）";
        ClearTagsButton.IsEnabled = count > 0;
        foreach (var choice in _bookTags.Concat(_screenTags))
            choice.SetSelected(Selection.SelectedTagIds.Contains(choice.Tag.Id));
    }

    private sealed class TagFilterChoice(WorkTag tag) : INotifyPropertyChanged
    {
        public WorkTag Tag { get; } = tag;
        public bool IsSelected { get; private set; }
        public event PropertyChangedEventHandler? PropertyChanged;

        public void SetSelected(bool selected)
        {
            if (IsSelected == selected) return;
            IsSelected = selected;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsSelected)));
        }
    }

    private void ApplyFilters()
    {
        _coverMotion.Cancel();
        VisibleWorks.Clear();
        foreach (var work in Selection.Filter(_works, showTagStandings: !IsMonthView)) VisibleWorks.Add(work);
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
            System.Windows.Controls.Primitives.Selector.SetIsSelected(button, Equals(button.Tag, Selection.Kind));
        foreach (var button in new[] { RecentSortButton, RatingSortButton })
            System.Windows.Controls.Primitives.Selector.SetIsSelected(button, Equals(button.Tag, Selection.SortOrder));
    }

    public void RefreshMonths()
    {
        _refreshing = true;
        try
        {
            LibraryMonths.Clear();
            foreach (var month in LibraryMonth.Group(VisibleWorks)) LibraryMonths.Add(month);
            var expanded = IsMonthView ? LibraryMonths.FirstOrDefault(month => month.Key == Selection.ExpandedMonthKey) : null;
            ExpandedMonthWorks.Clear();
            if (expanded is not null) foreach (var work in expanded.Works) ExpandedMonthWorks.Add(work);
            else Selection.Expand(null);
            MonthBackButton.Visibility = expanded is null ? Visibility.Collapsed : Visibility.Visible;
            RegularWorksHeader.Visibility = expanded is null ? Visibility.Collapsed : Visibility.Visible;
            LibraryMonthHeading.Text = expanded is null ? string.Empty : $"{expanded.Label}（{expanded.CountLabel}）";
            System.Windows.Controls.Primitives.Selector.SetIsSelected(CoverViewButton, !IsMonthView);
            System.Windows.Controls.Primitives.Selector.SetIsSelected(MonthViewButton, IsMonthView);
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
        _workPages.Clear();
        if (IsMonthOverview)
        {
            var columns = Math.Max(1, (int)(width / MonthTileWidth));
            var rows = Math.Max(1, (int)(height / MonthRowHeight));
            _monthPageSize = columns * rows;
            PageCount = Math.Max(1, (int)Math.Ceiling((double)LibraryMonths.Count / _monthPageSize));
        }
        else
        {
            // These measurements match the compact item and group templates in LibraryView.xaml.
            var columns = Math.Max(1, (int)((width - 28) / WorkTileWidth));
            var page = new List<WorkCard>();
            var counts = new Dictionary<string, int>();
            foreach (var work in CurrentWorks.OrderBy(work => work.Kind == "book" ? 0 : 1))
            {
                counts[work.Kind] = counts.GetValueOrDefault(work.Kind) + 1;
                var neededHeight = counts.Sum(group => WorkGroupOverhead + Math.Ceiling((double)group.Value / columns) * WorkRowHeight);
                if (page.Count > 0 && neededHeight > height)
                {
                    _workPages.Add(page.ToArray());
                    page.Clear();
                    counts.Clear();
                    counts[work.Kind] = 1;
                }
                page.Add(work);
            }
            if (page.Count > 0) _workPages.Add(page.ToArray());
            PageCount = Math.Max(1, _workPages.Count);
            if (firstWorkId is not null)
            {
                var containingPage = _workPages.FindIndex(pageWorks => pageWorks.Any(work => work.Id == firstWorkId));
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
            ReplacePageItems(PageWorks, !IsMonthOverview && _workPages.Count > 0 ? _workPages[PageIndex] : []);
            ReplacePageItems(PageMonths, IsMonthOverview ? LibraryMonths.Skip(PageIndex * _monthPageSize).Take(_monthPageSize) : []);
            WorkList.SelectedItem = null;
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

    private static void ReplacePageItems<T>(ObservableCollection<T> current, IEnumerable<T> items)
    {
        if (current.SequenceEqual(items)) return;
        current.Clear();
        foreach (var item in items) current.Add(item);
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
        var containingPage = _workPages.FindIndex(page => page.Any(work => work.Id == workId));
        SetPage(containingPage >= 0 ? containingPage : _rememberedPageIndex);
        WorkList.UpdateLayout();
        if (VisualTreeSearch.Find<ListBoxItem>(WorkList, item => item.DataContext is WorkCard work && work.Id == workId) is { } container)
        {
            _refreshing = true;
            try { container.Focus(); WorkList.SelectedItem = null; }
            finally { _refreshing = false; }
        }
    }

    private void OpenLibraryMonth_Click(object sender, RoutedEventArgs e)
    { if (sender is Button { Tag: LibraryMonth month }) OpenMonth(month.Key); }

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
        var index = PageMonths.ToList().FindIndex(month => month.Key == key);
        if (index >= 0 && MonthList.ItemContainerGenerator.ContainerFromIndex(index) is ContentPresenter presenter)
        {
            presenter.ApplyTemplate();
            (MonthList.ItemTemplate.FindName("MonthDeckButton", presenter) as Button)?.Focus();
        }
        if (first is not null)
            _coverMotion.Play(MonthTransitionLayer, from, CoverMotion.Find(MonthList, first.Id), image?.Source);
    }

    private void PreviousPage_Click(object sender, RoutedEventArgs e) => PreviousPage();
    private void NextPage_Click(object sender, RoutedEventArgs e) => NextPage();
    private void WorkList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_refreshing && WorkList.SelectedItem is WorkCard work)
        {
            WorkRequested?.Invoke(work.Id);
            _refreshing = true;
            try { WorkList.SelectedItem = null; }
            finally { _refreshing = false; }
        }
    }
    private void Filter_Click(object sender, RoutedEventArgs e)
    { if (sender is Button { Tag: string kind }) SetFilter(kind, Selection.Query); }
    private void Sort_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string sortOrder } || Selection.SortOrder == sortOrder) return;
        Selection.SetSortOrder(sortOrder);
        PageIndex = 0;
        ApplyFilters();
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
