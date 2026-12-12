using System.Windows;
using System.Windows.Input;
using Yiye.Controls;
using Yiye.Operations;
using Yiye.Data;
using Yiye.Models;
using Yiye.Export;
using Microsoft.Win32;
using System.IO;
namespace Yiye;

public enum LibraryPageKind { Home, Library, Detail, Thoughts, WorkThoughts, Settings }

public partial class MainWindow : Window
{
    private readonly LibraryApplication _library;
    private readonly List<MediaWork> _works = [];
    private IReadOnlyList<TagSummary> _tags = [];
    private int _navigationVersion;
    private string? _selectedWorkId;
    private bool _initialized;
    private bool _busy;
    private LibraryPageKind _detailOrigin = LibraryPageKind.Home;
    private LibraryPageKind _thoughtOrigin = LibraryPageKind.Thoughts;
    private double _thoughtsScrollOffset;
    private (string WorkId, double Offset)? _detailReturnPosition;
    private (string WorkId, double Offset)? _thoughtReturnPosition;
    private readonly CoverMotion _coverMotion = new();
    public Views.DashboardView HomeView => DashboardPage;
    public Views.LibraryView LibraryView => LibraryPage;
    public Views.WorkDetailView DetailView => DetailPage;
    public Views.ThoughtsView ThoughtsView => ThoughtsPage;
    public Views.WorkThoughtsView WorkThoughtsView => WorkThoughtsPage;
    public LibraryPageKind CurrentPage { get; private set; } = LibraryPageKind.Home;
    public MainWindow() : this(new LibraryApplication(new Database())) { }
    public MainWindow(LibraryApplication library)
    {
        _library = library;
        InitializeComponent();
        DashboardPage.WorkRequested += OpenWork;
        DashboardPage.AddWorkRequested += AddWork;
        DashboardPage.AuthorRequested += OpenAuthorInLibrary;
        LibraryPage.WorkRequested += OpenWork;
        LibraryPage.AddWorkRequested += AddWork;
        LibraryPage.ClearFilterRequested += ClearLibrarySearch;
        DetailPage.CompletionRequested += AddCompletion;
        ReadingPopover.Cancelled += CloseReadingPopover;
        ReadingPopover.Confirmed += ConfirmReadingCompletion;
        DetailPage.ExperienceRequested += EditExperience;
        DetailPage.EditRequested += EditWork;
        DetailPage.DeleteRequested += DeleteWork;
        DetailPage.CoversRequested += ManageCovers;
        DetailPage.PrimaryCoverRequested += ChangePrimaryCover;
        DetailPage.BackRequested += GoBack;
        DetailPage.TagRequested += OpenTagInLibrary;
        DetailPage.TagAdditionRequested += AddWorkTag;
        DetailPage.TagRemovalRequested += RemoveWorkTag;
        SettingsPage.TagRenameRequested += RenameWorkTag;
        SettingsPage.TagMergeRequested += MergeWorkTag;
        SettingsPage.TagDeleteRequested += DeleteWorkTag;
        SettingsPage.UnusedTagsCleanupRequested += CleanUnusedWorkTags;
        DetailPage.ThoughtsRequested += () => { if (DetailPage.Work is { } work) OpenThoughts(work.Id); };
        ThoughtsPage.WorkRequested += OpenThoughts;
        WorkThoughtsPage.BackRequested += GoBack;
        WorkThoughtsPage.WorkRequested += () => { if (WorkThoughtsPage.Work is { } work) OpenWork(work.Id); };
        WorkThoughtsPage.OriginRequested += EditOrigin;
        WorkThoughtsPage.AddNoteRequested += () => EditThoughtNote(null);
        WorkThoughtsPage.EditNoteRequested += note => EditThoughtNote(note);
        WorkThoughtsPage.ExportRequested += ExportThoughts;
        PreviewKeyDown += (_, e) =>
        {
            if (ReadingOverlay.IsVisible)
            {
                if (_busy || e.Key == Key.BrowserBack
                    || Keyboard.Modifiers == ModifierKeys.Control && e.Key == Key.F
                    || Keyboard.Modifiers == ModifierKeys.Alt && e.SystemKey == Key.Left)
                    e.Handled = true;
                return;
            }
            if (e.Key == Key.F && Keyboard.Modifiers == ModifierKeys.Control)
            {
                if (CurrentPage == LibraryPageKind.Thoughts && ThoughtsPage.FocusSearch())
                {
                    e.Handled = true;
                    return;
                }
                GlobalSearchBox.Focus();
                GlobalSearchBox.SelectAll();
                e.Handled = true;
                return;
            }
            if (!_busy && (CurrentPage is LibraryPageKind.Detail or LibraryPageKind.WorkThoughts) &&
                (e.Key == Key.BrowserBack || (e.SystemKey == Key.Left && Keyboard.Modifiers == ModifierKeys.Alt)))
            { GoBack(); e.Handled = true; }
        };
        SizeChanged += (_, _) => _coverMotion.Cancel();
        Loaded += async (_, _) => await RunAsync(InitializeLibraryAsync, "无法打开本地作品库");
        Closed += (_, _) => { _navigationVersion++; _coverMotion.Cancel(); };
    }
    public async Task InitializeLibraryAsync()
    {
        if (_initialized) return;
        await _library.InitializeAsync();
        _works.Clear();
        _works.AddRange(await _library.Works.GetWorksAsync());
        await RefreshTagCatalogAsync();
        LibraryPage.SetWorks(_works);
        ThoughtsPage.SetWorks(_works);
        DashboardPage.Render(_works, await _library.LoadDashboardAsync());
        _initialized = true;
        _ = LibraryPage.PrepareStartupCoversAsync();
    }
    public void ShowHome() => Navigate(LibraryPageKind.Home);
    public void ShowLibrary() => Navigate(LibraryPageKind.Library);
    public async Task ShowThoughtsAsync()
    {
        Navigate(LibraryPageKind.Thoughts);
        var version = _navigationVersion;
        var summaries = await _library.Thoughts.GetSummariesAsync(_works);
        if (version != _navigationVersion) return;
        ThoughtsPage.Render(summaries);
        ThoughtsPage.UpdateLayout();
        ThoughtsPage.RestoreScroll(_thoughtsScrollOffset);
    }
    public async Task OpenThoughtsAsync(string workId, bool preserveOrigin = false)
    {
        _coverMotion.Cancel();
        if (CurrentPage == LibraryPageKind.Detail && DetailPage.Work is { } detailWork)
            _detailReturnPosition = (detailWork.Id, DetailPage.ScrollOffset);
        var offset = CurrentPage == LibraryPageKind.WorkThoughts && _selectedWorkId == workId
            ? WorkThoughtsPage.ScrollOffset
            : CurrentPage == LibraryPageKind.Detail && _thoughtReturnPosition is { } position && position.WorkId == workId
                ? position.Offset : 0;
        if (!preserveOrigin && CurrentPage != LibraryPageKind.WorkThoughts)
        {
            _thoughtOrigin = CurrentPage == LibraryPageKind.Detail && _detailOrigin != LibraryPageKind.WorkThoughts
                ? LibraryPageKind.Detail : LibraryPageKind.Thoughts;
            if (CurrentPage == LibraryPageKind.Thoughts) _thoughtsScrollOffset = ThoughtsPage.ScrollOffset;
        }
        var version = ++_navigationVersion;
        _selectedWorkId = workId;
        CurrentPage = LibraryPageKind.WorkThoughts;
        WorkThoughtsPage.Clear();
        SetPageVisibility(CurrentPage);
        var thoughts = await _library.Thoughts.GetWorkThoughtsAsync(workId);
        if (version != _navigationVersion || _selectedWorkId != workId) return;
        if (thoughts is null) { await ShowThoughtsAsync(); return; }
        WorkThoughtsPage.Render(thoughts);
        WorkThoughtsPage.SetReturnPath(_thoughtOrigin == LibraryPageKind.Detail);
        WorkThoughtsPage.UpdateLayout();
        WorkThoughtsPage.RestoreScroll(offset);
    }
    private void Navigate(LibraryPageKind page)
    {
        _coverMotion.Cancel();
        _navigationVersion++;
        CurrentPage = page;
        _selectedWorkId = null;
        _detailReturnPosition = null;
        _thoughtReturnPosition = null;
        DetailPage.Clear();
        WorkThoughtsPage.Clear();
        SetPageVisibility(page);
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
        var section = page == LibraryPageKind.Detail ? _detailOrigin : page;
        if (section == LibraryPageKind.WorkThoughts) section = LibraryPageKind.Thoughts;
        System.Windows.Controls.Primitives.Selector.SetIsSelected(HomeButton, section == LibraryPageKind.Home);
        System.Windows.Controls.Primitives.Selector.SetIsSelected(LibraryButton, section == LibraryPageKind.Library);
        System.Windows.Controls.Primitives.Selector.SetIsSelected(ThoughtsButton, section == LibraryPageKind.Thoughts);
        System.Windows.Controls.Primitives.Selector.SetIsSelected(SettingsButton, section == LibraryPageKind.Settings);
    }
    public async Task OpenWorkAsync(string workId, MediaWork? updatedWork = null)
    {
        _coverMotion.Cancel();
        if (CurrentPage == LibraryPageKind.WorkThoughts && WorkThoughtsPage.Work is { } thoughtWork)
            _thoughtReturnPosition = (thoughtWork.Id, WorkThoughtsPage.ScrollOffset);
        var opening = CurrentPage != LibraryPageKind.Detail;
        var detailOffset = !opening && _selectedWorkId == workId ? DetailPage.ScrollOffset
            : CurrentPage == LibraryPageKind.WorkThoughts && _detailReturnPosition is { } position && position.WorkId == workId
                ? position.Offset : 0;
        if (opening && !(CurrentPage == LibraryPageKind.WorkThoughts && _thoughtOrigin == LibraryPageKind.Detail))
            _detailOrigin = CurrentPage;
        FrameworkElement origin = _detailOrigin == LibraryPageKind.Library ? LibraryPage : DashboardPage;
        var image = opening && (_detailOrigin is LibraryPageKind.Home or LibraryPageKind.Library) ? CoverMotion.Find(origin, workId) : null;
        var from = CoverMotion.Bounds(image, CoverTransitionLayer);
        if (opening && _detailOrigin == LibraryPageKind.Library) LibraryPage.RememberPosition();
        if (opening && _detailOrigin == LibraryPageKind.Home) DashboardPage.RememberPosition();
        var version = ++_navigationVersion;
        _selectedWorkId = workId;
        CurrentPage = LibraryPageKind.Detail;
        DetailPage.Clear(preserveDisclosures: !opening || _detailReturnPosition?.WorkId == workId);
        SetPageVisibility(CurrentPage);
        var detail = updatedWork?.Id == workId
            ? await _library.LoadWorkAsync(updatedWork)
            : await _library.LoadWorkAsync(workId);
        if (version != _navigationVersion || _selectedWorkId != workId) return;
        if (detail is null) { ShowLibrary(); return; }
        DetailPage.SetReturnPath(_detailOrigin switch
        {
            LibraryPageKind.Library => LibraryPage.ReturnLabel,
            LibraryPageKind.WorkThoughts => "返回思绪",
            _ => "返回首页"
        }, _detailOrigin != LibraryPageKind.WorkThoughts);
        DetailPage.Render(detail, _tags);
        DetailPage.RestoreScroll(detailOffset);
        DetailPage.UpdateLayout();
        _coverMotion.Play(CoverTransitionLayer, from, DetailPage.CoverAnchor, image?.Source);
    }
    public async void GoBack()
    {
        if (_busy) return;
        if (CurrentPage == LibraryPageKind.WorkThoughts && _selectedWorkId is { } thoughtWorkId)
        {
            await RunAsync(() => _thoughtOrigin == LibraryPageKind.Detail ? OpenWorkAsync(thoughtWorkId) : ShowThoughtsAsync(), "无法返回");
            return;
        }
        if (CurrentPage != LibraryPageKind.Detail) return;
        if (_detailOrigin == LibraryPageKind.WorkThoughts && _selectedWorkId is { } detailWorkId)
        {
            await RunAsync(() => OpenThoughtsAsync(detailWorkId, preserveOrigin: true), "无法返回思绪");
            return;
        }
        _coverMotion.Cancel();
        var workId = _selectedWorkId;
        var from = CoverMotion.Bounds(DetailPage.CoverAnchor, CoverTransitionLayer);
        var source = DetailPage.CoverImageSource;
        Navigate(_detailOrigin);
        FrameworkElement destination = _detailOrigin == LibraryPageKind.Library ? LibraryPage : DashboardPage;
        destination.UpdateLayout();
        if (workId is null) return;
        if (_detailOrigin == LibraryPageKind.Library) LibraryPage.RestorePosition(workId);
        else DashboardPage.RestorePosition(workId);
        _coverMotion.Play(CoverTransitionLayer, from, CoverMotion.Find(destination, workId), source);
    }
    public async Task ApplyChangeAsync(WorkChange change)
    {
        var changesWork = change.Kind != WorkChangeKind.Thoughts;
        var updateCoversInPlace = change.Kind == WorkChangeKind.Covers && change.Work is not null &&
            CurrentPage == LibraryPageKind.Detail && DetailPage.Work?.Id == change.WorkId;
        if (updateCoversInPlace && change.Work is { } work)
        {
            var version = _navigationVersion;
            var covers = await _library.Covers.GetCoversAsync(work.Id);
            if (_navigationVersion == version) DetailPage.RenderCovers(work, covers);
        }
        if (changesWork)
        {
            var index = _works.FindIndex(work => work.Id == change.WorkId);
            if (change.Work is null) { if (index >= 0) _works.RemoveAt(index); }
            else if (index >= 0) _works[index] = change.Work;
            else _works.Add(change.Work);
            if (change.Kind is WorkChangeKind.Removed or WorkChangeKind.Metadata) await RefreshTagCatalogAsync();
            LibraryPage.SetWorks(_works);
            ThoughtsPage.SetWorks(_works);
            DashboardPage.Render(_works, await _library.LoadDashboardAsync());
        }
        if (changesWork && !updateCoversInPlace && CurrentPage == LibraryPageKind.Detail && _selectedWorkId == change.WorkId)
        {
            if (change.Kind == WorkChangeKind.Removed) ShowHome();
            else await OpenWorkAsync(change.WorkId, change.Work);
        }
        else if (CurrentPage == LibraryPageKind.WorkThoughts && _selectedWorkId == change.WorkId)
        {
            if (change.Kind == WorkChangeKind.Removed) await ShowThoughtsAsync();
            else await OpenThoughtsAsync(change.WorkId, preserveOrigin: true);
        }
        else if (CurrentPage == LibraryPageKind.Thoughts)
        {
            var version = _navigationVersion;
            var summaries = await _library.Thoughts.GetSummariesAsync(_works);
            if (version == _navigationVersion) ThoughtsPage.Render(summaries);
        }
    }
    private void Settings_Click(object sender, RoutedEventArgs e)
    {
        Navigate(LibraryPageKind.Settings);
        SettingsPage.ShowLibrarySettings(_library.DatabasePath);
        SettingsPage.CloseTagRename();
    }
    private void Home_Click(object sender, RoutedEventArgs e) => ShowHome();
    private void Library_Click(object sender, RoutedEventArgs e) => ShowLibrary();
    private async void Thoughts_Click(object sender, RoutedEventArgs e) => await RunAsync(ShowThoughtsAsync, "无法打开思绪");
    private void GlobalAddWork_Click(object sender, RoutedEventArgs e) => AddWork();
    private void GlobalSearch_Click(object sender, RoutedEventArgs e) => SearchLibrary();
    private void GlobalSearch_TextChanged(object sender, System.Windows.Controls.TextChangedEventArgs e)
    {
        var hasText = !string.IsNullOrEmpty(GlobalSearchBox.Text);
        GlobalSearchClearButton.Visibility = hasText ? Visibility.Visible : Visibility.Collapsed;
        if (!hasText && CurrentPage == LibraryPageKind.Library && LibraryPage.Selection.Query.Length > 0)
        {
            LibraryPage.SetFilter(LibraryPage.Selection.Kind, string.Empty);
        }
    }
    private void GlobalSearchClear_Click(object sender, RoutedEventArgs e)
    {
        GlobalSearchBox.Clear();
        if (CurrentPage == LibraryPageKind.Library)
        {
            LibraryPage.SetFilter(LibraryPage.Selection.Kind, string.Empty);
        }
        GlobalSearchBox.Focus();
    }
    private void GlobalSearch_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape && !string.IsNullOrEmpty(GlobalSearchBox.Text))
        {
            GlobalSearchBox.Clear();
            if (CurrentPage == LibraryPageKind.Library)
            {
                LibraryPage.SetFilter(LibraryPage.Selection.Kind, string.Empty);
            }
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
        LibraryPage.ClearFilters();
        LibraryPage.SetFilter("book", author);
    }
    private void ClearLibrarySearch()
    {
        GlobalSearchBox.Clear();
        LibraryPage.ClearFilters();
    }

    private void OpenTagInLibrary(WorkTag tag)
    {
        GlobalSearchBox.Clear();
        Navigate(LibraryPageKind.Library);
        LibraryPage.OpenTagFilter(tag);
    }

    private async Task RefreshTagCatalogAsync()
    {
        _tags = await _library.Tags.GetSummariesAsync();
        LibraryPage.SetTagCatalog(_tags);
        SettingsPage.RenderTags(_tags);
    }

    private async void AddWorkTag(string name)
    {
        if (DetailPage.Work is not { } work) return;
        await MutateAsync(async () =>
        {
            await _library.Tags.AttachAsync(work.Id, name);
            await RefreshWorkTagsAsync(work.Id);
            DetailPage.CloseTagEditor();
        }, "无法添加标签");
    }

    private async void RemoveWorkTag(WorkTag tag)
    {
        if (DetailPage.Work is not { } work) return;
        await MutateAsync(async () =>
        {
            await _library.Tags.DetachAsync(work.Id, tag.Id);
            await RefreshWorkTagsAsync(work.Id);
        }, "无法移除标签");
    }

    private async Task RefreshWorkTagsAsync(string workId)
    {
        var work = await _library.Works.GetWorkAsync(workId);
        await RefreshTagCatalogAsync();
        if (work is null) return;
        var index = _works.FindIndex(item => item.Id == workId);
        if (index >= 0) _works[index] = work;
        LibraryPage.SetWorks(_works);
        ThoughtsPage.SetWorks(_works);
        if (CurrentPage == LibraryPageKind.Detail && DetailPage.Work?.Id == workId)
            DetailPage.RenderTags(work, _tags);
    }

    private async void RenameWorkTag(WorkTag tag, string name)
    {
        await MutateAsync(async () =>
        {
            await _library.Tags.RenameAsync(tag.Id, name);
            await ReloadWorksAndTagsAsync();
            SettingsPage.CloseTagRename();
        }, "无法重命名标签");
    }

    private async void MergeWorkTag(WorkTag source, WorkTag target)
    {
        await MutateAsync(async () =>
        {
            await _library.Tags.MergeAsync(source.Id, target.Id);
            await ReloadWorksAndTagsAsync();
            SettingsPage.CloseTagRename();
        }, "无法合并标签");
    }

    private async void DeleteWorkTag(WorkTag tag)
    {
        var answer = MessageBox.Show(this, $"确定删除标签「{tag.Name}」？\n\n仅移除标签及关联，作品本身不受影响。",
            "删除标签", MessageBoxButton.YesNo, MessageBoxImage.Warning);
        if (answer != MessageBoxResult.Yes) return;
        await MutateAsync(async () =>
        {
            await _library.Tags.DeleteAsync(tag.Id);
            await ReloadWorksAndTagsAsync();
            SettingsPage.CloseTagRename();
        }, "无法删除标签");
    }

    private async void CleanUnusedWorkTags()
    {
        await MutateAsync(async () =>
        {
            await _library.Tags.DeleteUnusedAsync();
            await RefreshTagCatalogAsync();
            SettingsPage.CloseTagRename();
        }, "无法清理空标签");
    }

    private async Task ReloadWorksAndTagsAsync()
    {
        var works = await _library.Works.GetWorksAsync();
        _works.Clear();
        _works.AddRange(works);
        await RefreshTagCatalogAsync();
        LibraryPage.SetWorks(_works);
        ThoughtsPage.SetWorks(_works);
    }
    private async void OpenWork(string workId) => await RunAsync(() => OpenWorkAsync(workId), "无法打开作品");
    private async void OpenThoughts(string workId) => await RunAsync(() => OpenThoughtsAsync(workId), "无法打开思绪");
    private async void AddWork()
    {
        if (!_initialized || _busy) return;
        var fromThoughts = CurrentPage is LibraryPageKind.Thoughts or LibraryPageKind.WorkThoughts;
        var dialog = new AddWorkWindow { Owner = this };
        if (dialog.ShowDialog() != true || dialog.Work is not { } work) return;
        var existing = _works.FirstOrDefault(value => value.Kind == work.Kind && string.Equals(value.Title, work.Title, StringComparison.CurrentCultureIgnoreCase));
        if (existing is not null)
        {
            var choice = MessageBox.Show(this, $"打开已有的《{existing.Title}》？\n\n选「否」会另建同名作品。",
                "已有同名作品", MessageBoxButton.YesNoCancel, MessageBoxImage.Information);
            if (choice == MessageBoxResult.Yes) { await RunAsync(() => fromThoughts ? OpenThoughtsAsync(existing.Id) : OpenWorkAsync(existing.Id), "无法打开作品"); return; }
            if (choice != MessageBoxResult.No) return;
        }
        await MutateAsync(async () =>
        {
            var change = await _library.AddWorkAsync(work);
            await ApplyChangeAsync(change);
            if (fromThoughts) await OpenThoughtsAsync(work.Id);
            else await OpenWorkAsync(work.Id, change.Work);
        }, "无法添加作品");
    }
    private async void AddCompletion()
    {
        if (_busy || DetailPage.Work is not { } work) return;
        if (work.Kind == "book")
        {
            if (ReadingOverlay.IsVisible) return;
            ReadingPopover.Prepare(work.Id);
            ReadingOverlay.Visibility = Visibility.Visible;
            ReadingOverlayScroll.ScrollToTop();
            ReadingOverlay.UpdateLayout();
            ReadingPopover.Enter();
            return;
        }
        var dialog = new AddExperienceWindow(work.Id, work.Kind) { Owner = this };
        if (dialog.ShowDialog() != true || dialog.Experience is not { } experience) return;
        await SaveNewCompletionAsync(experience);
    }

    private void CloseReadingPopover()
    {
        ReadingOverlay.Visibility = Visibility.Collapsed;
        DetailPage.FocusCompletionAction();
    }

    private async void ConfirmReadingCompletion(MediaExperience experience)
    {
        if (_busy || !ReadingOverlay.IsVisible || DetailPage.Work?.Id != experience.WorkId) return;
        _busy = true;
        ReadingPopover.SetSaving(true);
        WorkChange? change;
        try
        {
            change = await _library.SaveCompletionAsync(experience, editing: false);
        }
        catch
        {
            change = await FindSavedReadingAsync(experience);
        }
        finally
        {
            ReadingPopover.SetSaving(false);
        }

        try
        {
            if (change is null)
            {
                ReadingPopover.ShowSaveError();
                return;
            }

            ReadingOverlay.Visibility = Visibility.Collapsed;
            await RunAsync(async () =>
            {
                await ApplyChangeAsync(change);
                if (CurrentPage == LibraryPageKind.Detail && DetailPage.Work?.Id == experience.WorkId)
                    DetailPage.ShowCompletionSaved();
            }, "记录已保存，页面刷新失败");
            if (CurrentPage == LibraryPageKind.Detail && DetailPage.Work?.Id == experience.WorkId)
                DetailPage.FocusCompletionAction();
        }
        finally { _busy = false; }
    }

    private async Task<WorkChange?> FindSavedReadingAsync(MediaExperience experience)
    {
        // A refresh can fail after the insert committed. The draft ID also stays
        // stable across retries, so an uncertain outcome cannot add duplicates.
        try
        {
            var saved = await _library.Experiences.GetExperiencesAsync(experience.WorkId);
            if (saved.Any(item => item.Id == experience.Id))
                return new WorkChange(experience.WorkId, WorkChangeKind.Experiences, await _library.Works.GetWorkAsync(experience.WorkId));
        }
        catch { }
        return null;
    }

    private Task SaveNewCompletionAsync(MediaExperience experience) =>
        MutateAsync(async () =>
        {
            await ApplyChangeAsync(await _library.SaveCompletionAsync(experience, editing: false));
            if (CurrentPage == LibraryPageKind.Detail && DetailPage.Work?.Id == experience.WorkId)
                DetailPage.ShowCompletionSaved();
        }, "无法保存本次记录");
    private async void EditExperience(MediaExperience experience)
    {
        if (_busy || DetailPage.Work is not { } work) return;
        await MutateAsync(async () =>
        {
            var progress = await _library.Experiences.GetHistoricalProgressAsync(experience.Id);
            var dialog = new AddExperienceWindow(work.Id, work.Kind, experience, progress) { Owner = this };
            if (dialog.ShowDialog() != true) return;
            if (dialog.DeleteRequested) await ApplyChangeAsync(await _library.DeleteExperienceAsync(experience));
            else if (dialog.Experience is { } edited)
            {
                await ApplyChangeAsync(await _library.SaveCompletionAsync(edited, editing: true));
                if (CurrentPage == LibraryPageKind.Detail && DetailPage.Work?.Id == edited.WorkId)
                    DetailPage.ShowCompletionSaved();
            }
        }, "无法处理本次记录", disableWindow: false);
    }
    private async void EditWork()
    {
        if (_busy || DetailPage.Work is not { } work) return;
        var dialog = new AddWorkWindow(work) { Owner = this };
        if (dialog.ShowDialog() != true || dialog.Work is not { } edited) return;
        await MutateAsync(async () => await ApplyChangeAsync(await _library.EditWorkAsync(edited)), "无法更新作品");
    }
    private async void DeleteWork()
    {
        if (_busy || DetailPage.Work is not { } work) return;
        if (MessageBox.Show(this, $"删除《{work.Title}》及其阅读或观看记录、进度、思绪和封面？\n\n删除后无法恢复。",
            "删除作品", MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes) return;
        await MutateAsync(async () => await ApplyChangeAsync(await _library.DeleteWorkAsync(work.Id)), "无法删除作品");
    }
    private async void ManageCovers()
    {
        if (_busy || DetailPage.Work is not { } work) return;
        var dialog = new ManageCoversWindow(_library.Covers, work) { Owner = this };
        dialog.ShowDialog();
        if (dialog.HasChanges)
            await MutateAsync(async () => await ApplyChangeAsync(await _library.CoversChangedAsync(work.Id)), "无法刷新封面");
    }
    private async void ChangePrimaryCover(WorkCover cover)
    {
        if (_busy || DetailPage.Work?.Id != cover.WorkId) return;
        await MutateAsync(async () =>
        {
            await _library.Covers.SetPrimaryCoverAsync(cover.WorkId, cover.Id);
            await RunAsync(async () => await ApplyChangeAsync(await _library.CoversChangedAsync(cover.WorkId)),
                "主封面已保存，页面刷新失败");
        }, "无法更换主封面");
    }
    private async void EditOrigin()
    {
        if (_busy || WorkThoughtsPage.Work is not { } work) return;
        _busy = true;
        try
        {
            var thoughts = await _library.Thoughts.GetWorkThoughtsAsync(work.Id);
            if (thoughts is null) return;
            var draft = thoughts.Origin;
            while (true)
            {
                var dialog = new OriginWindow(draft) { Owner = this };
                if (dialog.ShowDialog() != true) return;
                draft = dialog.Origin;
                WorkChange change;
                IsEnabled = false;
                try { change = await _library.SaveOriginAsync(work.Id, draft); }
                catch (Exception exception)
                {
                    MessageBox.Show(this, $"{exception.Message}\n\n草稿已保留，可以重试。", "无法保存缘起", MessageBoxButton.OK, MessageBoxImage.Error);
                    continue;
                }
                finally { IsEnabled = true; }
                await RunAsync(() => ApplyChangeAsync(change), "缘起已保存，页面刷新失败");
                return;
            }
        }
        catch (Exception exception) { MessageBox.Show(this, exception.Message, "无法打开缘起", MessageBoxButton.OK, MessageBoxImage.Error); }
        finally { _busy = false; IsEnabled = true; }
    }
    private async void EditThoughtNote(ThoughtNote? existing)
    {
        if (_busy || WorkThoughtsPage.Work is not { } work) return;
        _busy = true;
        try
        {
            var draft = existing;
            var editing = existing is not null;
            while (true)
            {
                var dialog = new ThoughtNoteWindow(work.Id, draft, editing) { Owner = this };
                if (dialog.ShowDialog() != true) return;
                if (dialog.Note is { } entered) draft = entered;
                if (draft is null) return;
                WorkChange change;
                IsEnabled = false;
                try
                {
                    change = dialog.DeleteRequested && editing
                        ? await _library.DeleteThoughtNoteAsync(draft)
                        : await _library.SaveThoughtNoteAsync(draft, editing);
                }
                catch (Exception exception)
                {
                    MessageBox.Show(this, $"{exception.Message}\n\n草稿已保留，可以重试。", "无法保存随记", MessageBoxButton.OK, MessageBoxImage.Error);
                    continue;
                }
                finally { IsEnabled = true; }
                await RunAsync(() => ApplyChangeAsync(change), "随记已保存，页面刷新失败");
                return;
            }
        }
        finally { _busy = false; IsEnabled = true; }
    }
    private async void ExportThoughts()
    {
        if (_busy || WorkThoughtsPage.Work is not { } work) return;
        var safeTitle = string.Concat(work.Title.Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '_' : c));
        if (safeTitle.Length > 80) safeTitle = safeTitle[..80];
        var dialog = new SaveFileDialog
        {
            Title = "导出思绪", Filter = "Markdown 文件 (*.md)|*.md", DefaultExt = ".md",
            FileName = $"{safeTitle}（思绪）.md", AddExtension = true, OverwritePrompt = true
        };
        if (dialog.ShowDialog(this) != true) return;
        await MutateAsync(async () =>
        {
            var thoughts = await _library.Thoughts.GetWorkThoughtsAsync(work.Id)
                ?? throw new InvalidOperationException("这部作品已不存在。");
            await ThoughtsOkfExporter.ExportAsync(thoughts, dialog.FileName);
            MessageBox.Show(this, $"已导出到：\n{dialog.FileName}", "思绪已导出", MessageBoxButton.OK, MessageBoxImage.Information);
        }, "无法导出思绪");
    }
    private async Task MutateAsync(Func<Task> action, string errorTitle, bool disableWindow = true)
    {
        if (_busy) return;
        _busy = true;
        if (disableWindow) IsEnabled = false;
        try { await RunAsync(action, errorTitle); }
        finally { IsEnabled = true; _busy = false; }
    }
    private async Task RunAsync(Func<Task> action, string errorTitle)
    {
        try { await action(); }
        catch (Exception exception) { MessageBox.Show(this, exception.Message, errorTitle, MessageBoxButton.OK, MessageBoxImage.Error); }
    }
}
