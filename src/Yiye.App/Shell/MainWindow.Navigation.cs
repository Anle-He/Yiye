using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Threading;
using Yiye.Controls;
using Yiye.Models;

namespace Yiye;

public partial class MainWindow
{
    private string? _renderedThoughtsQuery;

    private async Task PrepareSectionsAsync()
    {
        var version = _navigation.Version;
        bool OnHome() => IsLoaded && DashboardPage.IsVisible && _navigation.Version == version;

        // Let WPF paint the dashboard first. A navigation or close takes priority over every slice.
        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
        if (!OnHome()) return;
        await LibraryPage.PrepareStartupTilesAsync(OnHome);
        foreach (var page in new UserControl[] { LibraryPage, ThoughtsPage, SettingsPage })
        {
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            if (!OnHome()) return;
            // Hidden lets WPF measure the page without exposing it to input or starting cover loads.
            page.Visibility = Visibility.Hidden;
        }
    }

    public async Task ShowHomeAsync()
    {
        Navigate(LibraryPageKind.Home);
        if (_dashboardDirty) await RefreshDashboardAsync();
    }

    public void ShowLibrary() => Navigate(LibraryPageKind.Library);
    public async Task ShowThoughtsAsync()
    {
        Navigate(LibraryPageKind.Thoughts);
        await RefreshThoughtsAsync(restoreScroll: true);
    }

    private async Task RefreshThoughtsAsync(bool restoreScroll = false)
    {
        var version = _navigation.Version;
        var query = ThoughtsPage.SearchText;
        if (query == _renderedThoughtsQuery) return;
        var summaries = await _library.Thoughts.GetSummariesAsync(_catalog.Works, query);
        if (version != _navigation.Version || query != ThoughtsPage.SearchText) return;
        ThoughtsPage.Render(summaries);
        _renderedThoughtsQuery = query;
        if (!restoreScroll || _navigation.ThoughtsListOffset <= 0) return;
        ThoughtsPage.UpdateLayout();
        ThoughtsPage.RestoreScroll(_navigation.ThoughtsListOffset);
    }

    private double CurrentScrollOffset => CurrentPage switch
    {
        LibraryPageKind.Thoughts => ThoughtsPage.ScrollOffset,
        LibraryPageKind.WorkThoughts => WorkThoughtsPage.ScrollOffset,
        LibraryPageKind.Detail => DetailPage.ScrollOffset,
        _ => 0
    };

    public async Task OpenThoughtsAsync(string workId)
    {
        _coverMotion.Cancel();
        var returning = CurrentPage == LibraryPageKind.Detail && WorkThoughtsPage.Work?.Id == workId;
        var visit = _navigation.Open(LibraryPageKind.WorkThoughts, workId, CurrentScrollOffset);
        // Reuse the measured note rows. Rebuilding them loses the reading position in long threads.
        if (returning && DetailPage.Work is { } work && work.Id == workId)
        {
            WorkThoughtsPage.SetWork(work);
            SetPageVisibility(CurrentPage);
            return;
        }
        WorkThoughtsPage.Clear(showLoading: true);
        SetPageVisibility(CurrentPage);
        var thoughts = await _library.Thoughts.GetWorkThoughtsAsync(workId);
        if (!_navigation.IsCurrent(visit)) return;
        if (thoughts is null) { await ShowThoughtsAsync(); return; }
        WorkThoughtsPage.Render(thoughts);
        WorkThoughtsPage.SetReturnPath(_navigation.BackPage == LibraryPageKind.Detail);
        WorkThoughtsPage.UpdateLayout();
        WorkThoughtsPage.RestoreScroll(visit.Offset);
    }

    private void Navigate(LibraryPageKind page)
    {
        _coverMotion.Cancel();
        var leavingWork = _navigation.WorkId is not null;
        _navigation.ShowSection(page);
        SetPageVisibility(page);
        if (leavingWork)
        {
            DetailPage.Clear();
            WorkThoughtsPage.Clear();
        }
    }

    private void SetPageVisibility(LibraryPageKind page)
    {
        ReadingOverlay.Visibility = Visibility.Collapsed;
        DashboardPage.Visibility = page == LibraryPageKind.Home ? Visibility.Visible : Visibility.Collapsed;
        LibraryPage.Visibility = page == LibraryPageKind.Library ? Visibility.Visible : Visibility.Collapsed;
        DetailPage.Visibility = page == LibraryPageKind.Detail ? Visibility.Visible : Visibility.Collapsed;
        ThoughtsPage.Visibility = page == LibraryPageKind.Thoughts ? Visibility.Visible : Visibility.Collapsed;
        WorkThoughtsPage.Visibility = page == LibraryPageKind.WorkThoughts ? Visibility.Visible : Visibility.Collapsed;
        SettingsPage.Visibility = page == LibraryPageKind.Settings ? Visibility.Visible : Visibility.Collapsed;
        foreach (var button in ShellNavigation.Children.OfType<Button>())
            Selector.SetIsSelected(button, Equals(button.Tag, _navigation.Section));
    }

    public async Task OpenWorkAsync(string workId, MediaWork? updatedWork = null)
    {
        _coverMotion.Cancel();
        var sourcePage = CurrentPage;
        FrameworkElement? origin = sourcePage switch
        {
            LibraryPageKind.Home => DashboardPage,
            LibraryPageKind.Library => LibraryPage,
            _ => null
        };
        var image = origin is null ? null : CoverMotion.Find(origin, workId);
        var from = CoverMotion.Bounds(image, CoverTransitionLayer);
        if (sourcePage == LibraryPageKind.Library) LibraryPage.RememberPosition();
        if (sourcePage == LibraryPageKind.Home) DashboardPage.RememberPosition();
        var visit = _navigation.Open(LibraryPageKind.Detail, workId, CurrentScrollOffset);
        DetailPage.Clear(preserveDisclosures: visit.RestoreDetail, showLoading: true);
        SetPageVisibility(CurrentPage);
        var detail = updatedWork?.Id == workId
            ? await _library.LoadWorkAsync(updatedWork)
            : await _library.LoadWorkAsync(workId);
        if (!_navigation.IsCurrent(visit)) return;
        if (detail is null) { ShowLibrary(); return; }
        DetailPage.SetReturnPath(_navigation.BackPage switch
        {
            LibraryPageKind.Library => LibraryPage.ReturnLabel,
            LibraryPageKind.WorkThoughts => "返回思绪",
            _ => "返回首页"
        }, _navigation.BackPage != LibraryPageKind.WorkThoughts);
        DetailPage.Render(detail, _tags);
        DetailPage.RestoreScroll(visit.Offset);
        DetailPage.UpdateLayout();
        _coverMotion.Play(CoverTransitionLayer, from, DetailPage.CoverAnchor, image?.Source);
    }

    public async void GoBack()
    {
        if (_busy || _navigation.WorkId is not { } workId || _navigation.BackPage is not { } target) return;

        if (target is LibraryPageKind.Home or LibraryPageKind.Library)
        {
            var from = CoverMotion.Bounds(DetailPage.CoverAnchor, CoverTransitionLayer);
            var source = DetailPage.CoverImageSource;
            if (target == LibraryPageKind.Home) await RunAsync(ShowHomeAsync, "无法刷新首页");
            else ShowLibrary();
            if (CurrentPage != target) return;
            FrameworkElement destination = target == LibraryPageKind.Library ? LibraryPage : DashboardPage;
            destination.UpdateLayout();
            if (target == LibraryPageKind.Library) LibraryPage.RestorePosition(workId);
            else DashboardPage.RestorePosition(workId);
            _coverMotion.Play(CoverTransitionLayer, from, CoverMotion.Find(destination, workId), source);
            return;
        }

        await RunAsync(() => target switch
        {
            LibraryPageKind.Detail => OpenWorkAsync(workId),
            LibraryPageKind.WorkThoughts => OpenThoughtsAsync(workId),
            _ => ShowThoughtsAsync()
        }, "无法返回");
    }

    private async void Section_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: LibraryPageKind section } || section == CurrentPage) return;
        if (section == LibraryPageKind.Home)
        {
            await RunAsync(ShowHomeAsync, "无法刷新首页");
            return;
        }
        if (section == LibraryPageKind.Thoughts)
        {
            await RunAsync(ShowThoughtsAsync, "无法打开思绪");
            return;
        }
        Navigate(section);
        if (section == LibraryPageKind.Settings) SettingsPage.ShowLibrarySettings(_library.DatabasePath);
    }

    private void GlobalAddWork_Click(object sender, RoutedEventArgs e) => AddWork();
    private void GlobalSearch_Click(object sender, RoutedEventArgs e) => SearchLibrary();
    private void GlobalSearch_TextChanged(object sender, TextChangedEventArgs e)
    {
        var hasText = !string.IsNullOrEmpty(GlobalSearchBox.Text);
        GlobalSearchClearButton.Visibility = hasText ? Visibility.Visible : Visibility.Collapsed;
        if (!hasText && LibraryPage.Selection.Query.Length > 0)
        {
            LibraryPage.SetFilter(LibraryPage.Selection.Kind, string.Empty);
        }
    }

    private void GlobalSearchClear_Click(object sender, RoutedEventArgs e)
    {
        GlobalSearchBox.Clear();
        GlobalSearchBox.Focus();
    }

    private void GlobalSearch_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape && !string.IsNullOrEmpty(GlobalSearchBox.Text))
        {
            GlobalSearchBox.Clear();
            e.Handled = true;
            return;
        }
        if (e.Key != Key.Enter) return;
        SearchLibrary();
        e.Handled = true;
    }

    private void SearchLibrary()
    {
        Navigate(LibraryPageKind.Library);
        LibraryPage.SetFilter(LibraryPage.Selection.SelectedTagIds.Count > 0 ? LibraryPage.Selection.Kind : "all", GlobalSearchBox.Text);
        GlobalSearchBox.Focus();
    }

    private void OpenAuthorInLibrary(string author)
    {
        GlobalSearchBox.Text = author;
        Navigate(LibraryPageKind.Library);
        LibraryPage.Selection.ClearTags();
        LibraryPage.SetFilter("book", author, exactAuthor: true);
    }

    private void ClearLibrarySearch()
    {
        LibraryPage.ClearFilters();
        GlobalSearchBox.Clear();
    }

    private void OpenTagInLibrary(WorkTag tag)
    {
        GlobalSearchBox.Clear();
        Navigate(LibraryPageKind.Library);
        LibraryPage.OpenTagFilter(tag);
    }

    private async void OpenWork(string workId) => await RunAsync(() => OpenWorkAsync(workId), "无法打开作品");
    private async void OpenThoughts(string workId) => await RunAsync(() => OpenThoughtsAsync(workId), "无法打开思绪");
}
