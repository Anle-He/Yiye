using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Yiye.Controls;
using Yiye.Models;
using Yiye.Presentation;
namespace Yiye.Views;

public partial class DashboardView : UserControl
{
    private double _returnOffset;
    private double _shelfWidth;
    private Button? _returnAction;
    private FrameworkElement? _hoveredAuthor;
    private FrameworkElement? _focusedAuthor;
    private FrameworkElement? _dismissedAuthor;
    private bool _preferKeyboardAuthor;
    private FrameworkElement? ActiveAuthor => _preferKeyboardAuthor
        ? _focusedAuthor ?? _hoveredAuthor
        : _hoveredAuthor ?? _focusedAuthor;
    public ObservableCollection<ShowcaseCard> DashboardTopBooks { get; } = [];
    public ObservableCollection<ShowcaseCard> DashboardTopScreens { get; } = [];
    public ObservableCollection<ShowcaseCard> DashboardRecentWorks { get; } = [];
    public ObservableCollection<AuthorCard> DashboardTopAuthors { get; } = [];
    public event Action<string>? WorkRequested;
    public DashboardView() { InitializeComponent(); DataContext = this; }
    public void Render(IReadOnlyList<MediaWork> works, DashboardShowcase showcase)
    {
        DashboardHero.Visibility = works.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        var overview = DashboardOverview.FromCompletedWorks(showcase.CompletedWorks);
        DashboardCollectionHeader.Visibility = overview.CompletedWorkCount > 0 ? Visibility.Visible : Visibility.Collapsed;
        DashboardBookCountText.Text = overview.BookCount.ToString();
        DashboardScreenCountText.Text = overview.ScreenCount.ToString();
        DashboardRatioLabel.Text = $"书籍 {overview.BookShare:P0}  影视 {overview.ScreenShare:P0}";
        BookRatioColumn.Width = new GridLength(overview.BookCount, GridUnitType.Star);
        ScreenRatioColumn.Width = new GridLength(overview.ScreenCount, GridUnitType.Star);
        DashboardBookRatio.CornerRadius = overview.ScreenCount == 0 ? new CornerRadius(4) : new CornerRadius(4, 0, 0, 4);
        DashboardScreenRatio.CornerRadius = overview.BookCount == 0 ? new CornerRadius(4) : new CornerRadius(0, 4, 4, 0);
        static IEnumerable<DashboardShowcaseItem> Ranked(IEnumerable<DashboardShowcaseItem> items) => items.Where(item => item.AggregateRank is not null)
            .OrderByDescending(item => item.AggregateRank).ThenByDescending(item => item.RatingCount).ThenByDescending(item => item.LatestCompletedOn).Take(3);
        DashboardTopBooks.Clear();
        foreach (var item in Ranked(showcase.CompletedWorks.Where(item => item.Kind == "book"))) DashboardTopBooks.Add(new(item, DashboardTopBooks.Count + 1));
        DashboardTopScreens.Clear();
        foreach (var item in Ranked(showcase.CompletedWorks.Where(item => item.Kind == "screen"))) DashboardTopScreens.Add(new(item, DashboardTopScreens.Count + 1));
        DashboardRecentWorks.Clear();
        foreach (var item in showcase.CompletedWorks.Where(item => item.CompletionCount > 0)
            .OrderByDescending(item => item.LatestCompletedOn).DistinctBy(item => item.WorkId).Take(6)) DashboardRecentWorks.Add(new(item));
        var hasRecentWorks = DashboardRecentWorks.Count > 0;
        RecentWorkPicker.Visibility = hasRecentWorks ? Visibility.Visible : Visibility.Collapsed;
        DashboardRecentEmptyState.Visibility = hasRecentWorks ? Visibility.Collapsed : Visibility.Visible;
        _hoveredAuthor = _focusedAuthor = _dismissedAuthor = null;
        UpdateAuthorScore();
        DashboardTopAuthors.Clear();
        foreach (var item in AuthorCard.CreateCloud(showcase.TopAuthors)) DashboardTopAuthors.Add(item);
        DashboardBookRanking.Visibility = DashboardTopBooks.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        DashboardScreenRanking.Visibility = DashboardTopScreens.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        DashboardAuthorRanking.Visibility = DashboardTopAuthors.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        UpdateRankingColumns();
        DashboardShowcasePanel.Visibility = works.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
    }
    private void DashboardColumns_SizeChanged(object sender, SizeChangedEventArgs e) => UpdateRankingColumns();

    private void UpdateRankingColumns()
    {
        var count = DashboardColumns.Children.OfType<UIElement>().Count(panel => panel.Visibility == Visibility.Visible);
        DashboardColumns.Visibility = count == 0 ? Visibility.Collapsed : Visibility.Visible;
        DashboardColumns.Columns = count > 1 && DashboardColumns.ActualWidth >= count * 260 ? count : 1;
    }

    private void AuthorWord_StateChanged(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement word) return;
        if (e.RoutedEvent == Mouse.MouseEnterEvent)
        {
            _hoveredAuthor = word;
            _preferKeyboardAuthor = false;
        }
        else if (e.RoutedEvent == Mouse.MouseLeaveEvent && _hoveredAuthor == word) _hoveredAuthor = null;
        else if (e.RoutedEvent == Keyboard.GotKeyboardFocusEvent)
        {
            _focusedAuthor = word;
            _preferKeyboardAuthor = true;
        }
        else if (e.RoutedEvent == Keyboard.LostKeyboardFocusEvent && _focusedAuthor == word) _focusedAuthor = null;
        if (_dismissedAuthor == word && (e.RoutedEvent == Mouse.MouseEnterEvent || e.RoutedEvent == Keyboard.GotKeyboardFocusEvent))
            _dismissedAuthor = null;
        UpdateAuthorScore();
    }

    private void UpdateAuthorScore()
    {
        var word = ActiveAuthor;
        var card = word != _dismissedAuthor && word is { IsVisible: true, DataContext: AuthorCard author } ? author : null;
        AuthorCloudScore.Text = card?.ScoreSummary ?? string.Empty;
        AuthorCloudScore.Visibility = card is null ? Visibility.Collapsed : Visibility.Visible;
    }
    private void AuthorWord_IsVisibleChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (e.NewValue is not false || sender is not FrameworkElement word) return;
        if (_hoveredAuthor == word) _hoveredAuthor = null;
        if (_focusedAuthor == word) _focusedAuthor = null;
        if (_dismissedAuthor == word) _dismissedAuthor = null;
        UpdateAuthorScore();
    }
    private void AuthorWord_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape && ActiveAuthor is { } word && word != _dismissedAuthor)
        {
            _dismissedAuthor = word;
            UpdateAuthorScore();
            e.Handled = true;
        }
    }
    public void RememberPosition() => _returnOffset = DashboardScroll.VerticalOffset;
    public void RestorePosition(string workId)
    {
        DashboardScroll.ScrollToVerticalOffset(_returnOffset);
        if (_returnAction is { IsVisible: true } && MatchesWork(_returnAction.Tag, workId)) _returnAction.Focus();
        else VisualTreeSearch.Find<Button>(this, button => button.IsVisible && MatchesWork(button.Tag, workId))?.Focus();
    }
    private static bool MatchesWork(object? value, string workId) => value is ShowcaseCard card && card.WorkId == workId;
    private void DashboardWork_Open(object sender, RoutedEventArgs e)
    {
        _returnAction = sender as Button;
        var id = ((sender as FrameworkElement)?.Tag as ShowcaseCard)?.WorkId;
        if (id is not null) WorkRequested?.Invoke(id);
    }
    private void Dashboard_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        UpdateDensity();
    }
    private void DashboardRecentSection_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        _shelfWidth = e.NewSize.Width;
        UpdateDensity();
    }
    private void UpdateDensity()
    {
        var availableWidth = ActualWidth > 0 ? ActualWidth : _shelfWidth + 56;
        var compact = ActualHeight is > 0 and < 600 || availableWidth is > 0 and < 996;
        Tag = compact ? "Compact" : "Regular";
        DashboardContent.Margin = compact ? new Thickness(24, 4, 24, 12) : new Thickness(28, 12, 28, 20);
        BookHeading.Margin = ScreenHeading.Margin = AuthorHeadingPanel.Margin = new Thickness(0, 0, 0, compact ? 6 : 10);
    }
}
