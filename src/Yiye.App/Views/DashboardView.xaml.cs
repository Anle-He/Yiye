using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using Yiye.Controls;
using Yiye.Models;
using Yiye.Presentation;
namespace Yiye.Views;

public partial class DashboardView : UserControl
{
    private double _returnOffset;
    private Button? _returnAction;
    private FrameworkElement? _hoveredAuthor;
    private FrameworkElement? _focusedAuthor;
    private FrameworkElement? _dismissedAuthor;
    private bool _preferKeyboardAuthor;
    private readonly Dictionary<ShowcaseCard, Brush> _recentCoverAccents = [];
    private FrameworkElement? ActiveAuthor => _preferKeyboardAuthor
        ? _focusedAuthor ?? _hoveredAuthor
        : _hoveredAuthor ?? _focusedAuthor;
    public ObservableCollection<ShowcaseCard> DashboardTopBooks { get; } = [];
    public ObservableCollection<ShowcaseCard> DashboardTopScreens { get; } = [];
    public ObservableCollection<ShowcaseCard> DashboardRecentWorks { get; } = [];
    public ObservableCollection<AuthorCard> DashboardTopAuthors { get; } = [];
    public event Action<string>? WorkRequested;
    public event Action<string>? AuthorRequested;
    public event Action? AddWorkRequested;
    public DashboardView() { InitializeComponent(); DataContext = this; }
    public void Render(IReadOnlyList<MediaWork> works, DashboardShowcase showcase)
    {
        DashboardHero.Visibility = works.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        var overview = DashboardOverview.FromCompletedWorks(showcase.CompletedWorks);
        DashboardCollectionHeader.Visibility = overview.CompletedWorkCount > 0 ? Visibility.Visible : Visibility.Collapsed;
        DashboardBookCountText.Text = overview.BookCount.ToString();
        DashboardScreenCountText.Text = overview.ScreenCount.ToString();
        var ratio = $"书籍 {overview.BookShare:P0}  影视 {overview.ScreenShare:P0}";
        DashboardCollectionHeader.ToolTip = ratio;
        AutomationProperties.SetName(DashboardCollectionHeader, $"读过 {overview.BookCount} 本书，看过 {overview.ScreenCount} 部影视");
        AutomationProperties.SetHelpText(DashboardCollectionHeader, ratio);
        static IEnumerable<DashboardShowcaseItem> Ranked(IEnumerable<DashboardShowcaseItem> items) => items.Where(item => item.AggregateRank is not null)
            .OrderByDescending(item => item.AggregateRank).ThenByDescending(item => item.RatingCount).ThenByDescending(item => item.LatestCompletedOn).Take(3);
        DashboardTopBooks.Clear();
        foreach (var item in Ranked(showcase.CompletedWorks.Where(item => item.Kind == "book"))) DashboardTopBooks.Add(new(item, DashboardTopBooks.Count + 1));
        DashboardTopScreens.Clear();
        foreach (var item in Ranked(showcase.CompletedWorks.Where(item => item.Kind == "screen"))) DashboardTopScreens.Add(new(item, DashboardTopScreens.Count + 1));
        DashboardRecentWorks.Clear();
        _recentCoverAccents.Clear();
        UpdateCountRules();
        var recent = showcase.CompletedWorks.Where(item => item.CompletionCount > 0)
            .OrderByDescending(item => item.LatestCompletedOn).DistinctBy(item => item.WorkId).Take(6).ToArray();
        for (var index = 0; index < recent.Length; index++)
            DashboardRecentWorks.Add(new(recent[index], index + 1, isLast: index == recent.Length - 1));
        var hasRecentWorks = DashboardRecentWorks.Count > 0;
        RecentWorkPicker.Visibility = hasRecentWorks ? Visibility.Visible : Visibility.Collapsed;
        DashboardRecentEmptyState.Visibility = hasRecentWorks ? Visibility.Collapsed : Visibility.Visible;
        _hoveredAuthor = _focusedAuthor = _dismissedAuthor = null;
        UpdateAuthorScore();
        DashboardTopAuthors.Clear();
        foreach (var item in AuthorCard.CreateShelf(showcase.TopAuthors)) DashboardTopAuthors.Add(item);
        DashboardBookRanking.Visibility = DashboardTopBooks.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        DashboardScreenRanking.Visibility = DashboardTopScreens.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        DashboardAuthorRanking.Visibility = DashboardTopAuthors.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        UpdateRankingColumns();
        DashboardShowcasePanel.Visibility = works.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
    }

    private void RecentCover_SourceChanged(object? sender, EventArgs e)
    {
        if (sender is not FoilCover { DataContext: ShowcaseCard card } cover ||
            !DashboardRecentWorks.Contains(card)) return;

        if (CoverAccent.FromImage(cover.Source) is { } accent)
            _recentCoverAccents[card] = accent;
        else
            _recentCoverAccents.Remove(card);
        UpdateCountRules();
    }

    private void UpdateCountRules()
    {
        DashboardBookRule.Background = FindAccent("book") ?? (Brush)FindResource("AccentStrongBrush");
        DashboardScreenRule.Stroke = FindAccent("screen") ?? (Brush)FindResource("DashboardScreenScoreBrush");
    }

    private Brush? FindAccent(string kind)
    {
        foreach (var work in DashboardRecentWorks)
        {
            if (work.Kind == kind && _recentCoverAccents.TryGetValue(work, out var accent))
                return accent;
        }
        return null;
    }

    private void DashboardColumns_SizeChanged(object sender, SizeChangedEventArgs e) => UpdateRankingColumns();

    private void UpdateRankingColumns()
    {
        var panels = DashboardColumns.Children.OfType<Border>().Where(panel => panel.Visibility == Visibility.Visible).ToArray();
        var sideBySide = panels.Length > 1 && DashboardColumns.ActualWidth >= panels.Length * 260;
        DashboardColumns.Visibility = panels.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
        DashboardColumns.Columns = sideBySide ? panels.Length : 1;
        for (var index = 0; index < panels.Length; index++)
        {
            var panel = panels[index];
            var followedByPanel = index < panels.Length - 1;
            panel.Margin = sideBySide
                ? new Thickness(index == 0 ? 0 : 6, 0, followedByPanel ? 6 : 0, 0)
                : new Thickness(0, 0, 0, followedByPanel ? 12 : 0);
        }
    }

    private void AuthorSpine_StateChanged(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement spine) return;
        if (e.RoutedEvent == Mouse.MouseEnterEvent)
        {
            _hoveredAuthor = spine;
            _preferKeyboardAuthor = false;
        }
        else if (e.RoutedEvent == Mouse.MouseLeaveEvent && _hoveredAuthor == spine) _hoveredAuthor = null;
        else if (e.RoutedEvent == Keyboard.GotKeyboardFocusEvent)
        {
            _focusedAuthor = spine;
            _preferKeyboardAuthor = true;
        }
        else if (e.RoutedEvent == Keyboard.LostKeyboardFocusEvent && _focusedAuthor == spine) _focusedAuthor = null;
        if (_dismissedAuthor == spine && (e.RoutedEvent == Mouse.MouseEnterEvent || e.RoutedEvent == Keyboard.GotKeyboardFocusEvent))
            _dismissedAuthor = null;
        UpdateAuthorScore();
    }

    private void UpdateAuthorScore()
    {
        var spine = ActiveAuthor;
        var active = spine != _dismissedAuthor && spine is { IsVisible: true, DataContext: AuthorCard } ? spine : null;
        var card = active?.DataContext as AuthorCard;
        AuthorSpotlightScore.Text = card?.SpotlightSummary ?? string.Empty;
        AuthorSpotlightScore.Visibility = card is null ? Visibility.Collapsed : Visibility.Visible;
        UpdateAuthorSpotlight(active);
    }

    private void UpdateAuthorSpotlight(FrameworkElement? activeSpine)
    {
        var animate = SystemParameters.ClientAreaAnimation;
        var duration = new Duration(TimeSpan.FromMilliseconds(140));
        for (var index = 0; index < AuthorShelf.Items.Count; index++)
        {
            if (AuthorShelf.ItemContainerGenerator.ContainerFromIndex(index) is not DependencyObject container)
                continue;
            var spine = VisualTreeSearch.Find<Border>(container, border => border.Name == "AuthorSpine");
            if (spine?.Child is not Border surface) continue;
            var isActive = ReferenceEquals(spine, activeSpine);
            var targetOpacity = activeSpine is null || isActive ? 1.0 : 0.72;
            var targetLift = isActive ? -6.0 : 0.0;
            if (surface.RenderTransform is not TranslateTransform translate || translate.IsFrozen)
            {
                translate = new TranslateTransform();
                surface.RenderTransform = translate;
            }
            if (!animate)
            {
                surface.BeginAnimation(OpacityProperty, null);
                surface.Opacity = targetOpacity;
                translate.BeginAnimation(TranslateTransform.YProperty, null);
                translate.Y = targetLift;
            }
            else
            {
                surface.BeginAnimation(OpacityProperty, new DoubleAnimation(targetOpacity, duration)
                {
                    EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
                });
                translate.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(targetLift, duration)
                {
                    EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
                });
            }
        }
    }
    private void AuthorSpine_IsVisibleChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (e.NewValue is not false || sender is not FrameworkElement spine) return;
        if (_hoveredAuthor == spine) _hoveredAuthor = null;
        if (_focusedAuthor == spine) _focusedAuthor = null;
        if (_dismissedAuthor == spine) _dismissedAuthor = null;
        UpdateAuthorScore();
    }
    private void AuthorSpine_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape && ActiveAuthor is { } spine && spine != _dismissedAuthor)
        {
            _dismissedAuthor = spine;
            UpdateAuthorScore();
            e.Handled = true;
            return;
        }
        if ((e.Key is Key.Enter or Key.Space) && sender is FrameworkElement { DataContext: AuthorCard card })
        {
            AuthorRequested?.Invoke(card.Author);
            e.Handled = true;
        }
    }
    private void AuthorSpine_Click(object sender, MouseButtonEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: AuthorCard card })
        {
            AuthorRequested?.Invoke(card.Author);
            e.Handled = true;
        }
    }
    private void DashboardAddWork_Click(object sender, RoutedEventArgs e) => AddWorkRequested?.Invoke();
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
    private void UpdateDensity()
    {
        var compact = ActualHeight is > 0 and < 600 || ActualWidth is > 0 and < 996;
        Tag = compact ? "Compact" : "Regular";
        DashboardContent.Margin = compact ? new Thickness(28, 8, 28, 12) : new Thickness(28, 14, 28, 20);
        BookHeading.Margin = ScreenHeading.Margin = AuthorHeadingPanel.Margin = new Thickness(0, 0, 0, compact ? 6 : 9);
    }
}
