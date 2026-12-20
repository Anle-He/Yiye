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
    private const double MinLeadCoverHeight = 154;
    private const double MaxLeadCoverHeight = 264;
    private double _returnOffset;
    private Button? _returnAction;
    private FrameworkElement? _hoveredAuthor;
    private FrameworkElement? _focusedAuthor;
    private FrameworkElement? _dismissedAuthor;
    private bool _preferKeyboardAuthor;
    private FrameworkElement? ActiveAuthor => _preferKeyboardAuthor
        ? _focusedAuthor ?? _hoveredAuthor
        : _hoveredAuthor ?? _focusedAuthor;
    public DashboardOverview Overview { get; private set; } = new(0, 0);

    public event Action<string>? WorkRequested;
    public event Action<string>? AuthorRequested;
    public event Action? AddWorkRequested;

    public DashboardView()
    {
        InitializeComponent();
        SetCoverHeight(MaxLeadCoverHeight);
        DataContext = Overview;
    }

    public void Render(IReadOnlyList<MediaWork> works, DashboardShowcase showcase)
    {
        _hoveredAuthor = _focusedAuthor = _dismissedAuthor = null;
        Overview = DashboardOverview.FromCompletedWorks(showcase.CompletedWorks, showcase.TopAuthors);
        DataContext = Overview;
        UpdateAuthorScore();

        DashboardHero.Visibility = works.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        DashboardCollectionHeader.Visibility = Overview.CompletedWorkCount > 0 ? Visibility.Visible : Visibility.Collapsed;
        DashboardBookCountText.Text = Overview.BookCount.ToString();
        DashboardScreenCountText.Text = Overview.ScreenCount.ToString();
        var ratio = $"书籍 {Overview.BookShare:P0}  影视 {Overview.ScreenShare:P0}";
        DashboardCollectionHeader.ToolTip = ratio;
        AutomationProperties.SetName(DashboardCollectionHeader, $"读过 {Overview.BookCount} 本书，看过 {Overview.ScreenCount} 部影视");
        AutomationProperties.SetHelpText(DashboardCollectionHeader, ratio);

        var hasRecentWorks = Overview.RecentWorks.Count > 0;
        RecentWorkPicker.Visibility = hasRecentWorks ? Visibility.Visible : Visibility.Collapsed;
        DashboardRecentEmptyState.Visibility = hasRecentWorks ? Visibility.Collapsed : Visibility.Visible;
        DashboardBookRanking.Visibility = Overview.BookRanks.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        DashboardScreenRanking.Visibility = Overview.ScreenRanks.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        DashboardAuthorRanking.Visibility = Overview.TopAuthors.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        UpdateRankingColumns();
        DashboardShowcasePanel.Visibility = works.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
    }

    public void UpdateCover(MediaWork work)
    {
        foreach (var card in Overview.RecentWorks.Concat(Overview.TopBooks).Concat(Overview.TopScreens))
            if (card.WorkId == work.Id) card.UpdateCover(work.PrimaryCoverPath);
    }

    private void DashboardColumns_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (e.WidthChanged) UpdateRankingColumns();
    }

    private void UpdateRankingColumns()
    {
        var panels = DashboardColumns.Children.OfType<Border>().Where(panel => panel.Visibility == Visibility.Visible).ToArray();
        DashboardColumns.Visibility = panels.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
        var sideBySide = DashboardColumns.ActualWidth >= panels.Length * 260;
        var spread = sideBySide && Overview.BookRanks.Count > 0 && Overview.ScreenRanks.Count > 0;
        BookRanks.Tag = spread ? "Left" : null;
        ScreenRanks.Tag = spread ? "Right" : null;
        ScreenHeading.Margin = new Thickness(spread ? 8 : 0, 0, 0, BookHeading.Margin.Bottom);
        for (var column = 0; column < DashboardColumns.ColumnDefinitions.Count; column++)
            DashboardColumns.ColumnDefinitions[column].Width = column < (sideBySide ? panels.Length : 1)
                ? new GridLength(1, GridUnitType.Star) : new GridLength(0);
        for (var index = 0; index < panels.Length; index++)
        {
            var panel = panels[index];
            Grid.SetColumn(panel, sideBySide ? index : 0);
            Grid.SetRow(panel, sideBySide ? 0 : index);
            panel.Margin = sideBySide
                ? new Thickness(index > 0 && panel == DashboardAuthorRanking ? 12 : 0, 0, 0, 0)
                : new Thickness(0, index > 0 ? 12 : 0, 0, 0);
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
        var animate = IsVisible && SystemParameters.ClientAreaAnimation;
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
        // Leaving Home hides every spine. Only a spine involved in the spotlight needs a reset.
        if (_hoveredAuthor != spine && _focusedAuthor != spine && _dismissedAuthor != spine) return;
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

    private void SetCoverHeight(double height)
    {
        var resources = RecentWorkPicker.Resources;
        if (Equals(resources["LeadCoverHeight"], height)) return;
        resources["LeadCoverHeight"] = height;
        resources["RecentCoverHeight"] = Math.Round(height * 0.74);
    }

    private void DashboardShowcasePanel_SizeChanged(object sender, SizeChangedEventArgs e) => FitRecentCovers();

    private void FitRecentCovers()
    {
        if (ActualHeight <= 0 || RecentWorkPicker.Visibility != Visibility.Visible) return;
        var lead = VisualTreeSearch.Find<Viewbox>(RecentWorkPicker, box => box.DataContext is ShowcaseCard { IsLead: true });
        if (lead is null) return;

        // Exclude the cover itself so a size change cannot feed back into the next height calculation.
        var margin = DashboardContent.Margin;
        var otherContent = DashboardShowcasePanel.ActualHeight - lead.ActualHeight + margin.Top + margin.Bottom;
        // Allow for pixel rounding at different scale factors. Longer lists still scroll at the minimum size.
        var available = Math.Floor(ActualHeight - otherContent - 2);
        SetCoverHeight(Math.Clamp(available, MinLeadCoverHeight, MaxLeadCoverHeight));
    }

    private void Dashboard_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        var compact = PageLayout.IsCompact(e.NewSize, minWidth: 1050, minHeight: 635);
        Tag = compact ? "Compact" : "Regular";
        DashboardContent.Margin = compact ? new Thickness(28, 8, 28, 12) : new Thickness(28, 14, 28, 14);
        BookHeading.Margin = AuthorHeadingPanel.Margin = new Thickness(0, 0, 0, compact ? 6 : 9);
        ScreenHeading.Margin = new Thickness(ScreenHeading.Margin.Left, 0, 0, BookHeading.Margin.Bottom);
        FitRecentCovers();
    }
}
