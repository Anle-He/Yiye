using System.Windows;
using System.Windows.Input;
using Yiye.Controls;
using Yiye.Data;
using Yiye.Models;
using Yiye.Operations;
using Yiye.Presentation;

namespace Yiye;

public partial class MainWindow : Window
{
    private readonly LibraryApplication _library;
    private readonly WorkCatalog _catalog = new();
    private IReadOnlyList<TagSummary> _tags = [];
    private readonly LibraryNavigation _navigation = new();
    private bool _initialized;
    private bool _busy;
    private readonly CoverMotion _coverMotion = new();
    public Views.DashboardView HomeView => DashboardPage;
    public Views.LibraryView LibraryView => LibraryPage;
    public Views.WorkDetailView DetailView => DetailPage;
    public Views.ThoughtsView ThoughtsView => ThoughtsPage;
    public Views.WorkThoughtsView WorkThoughtsView => WorkThoughtsPage;
    public LibraryPageKind CurrentPage => _navigation.Page;

    public MainWindow() : this(new LibraryApplication(new Database())) { }
    public MainWindow(LibraryApplication library)
    {
        _library = library;
        InitializeComponent();
        ConnectPages();
        PreviewKeyDown += HandleShortcut;
        SizeChanged += (_, _) => _coverMotion.Cancel();
        Loaded += async (_, _) => await RunAsync(InitializeLibraryAsync, "无法打开本地作品库");
        Closed += (_, _) => { _navigation.Invalidate(); _coverMotion.Cancel(); };
    }

    private void ConnectPages()
    {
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
        DetailPage.TagSealRequested += ChangeWorkTagSeal;
        DetailPage.TagRemovalRequested += RemoveWorkTag;
        SettingsPage.TagRenameRequested += RenameWorkTag;
        SettingsPage.TagMoveRequested += MoveWorkTag;
        SettingsPage.TagMergeRequested += MergeWorkTag;
        SettingsPage.TagDeleteRequested += DeleteWorkTag;
        SettingsPage.UnusedTagsCleanupRequested += CleanUnusedWorkTags;
        DetailPage.ThoughtsRequested += () => { if (DetailPage.Work is { } work) OpenThoughts(work.Id); };
        ThoughtsPage.WorkRequested += OpenThoughts;
        ThoughtsPage.SearchRequested += async () => await RunAsync(() => RefreshThoughtsAsync(), "无法搜索思绪");
        WorkThoughtsPage.BackRequested += GoBack;
        WorkThoughtsPage.WorkRequested += () => { if (WorkThoughtsPage.Work is { } work) OpenWork(work.Id); };
        WorkThoughtsPage.OriginRequested += EditOrigin;
        WorkThoughtsPage.AddNoteRequested += () => EditThoughtNote(null);
        WorkThoughtsPage.EditNoteRequested += EditThoughtNote;
        WorkThoughtsPage.ExportRequested += ExportThoughts;
    }

    private void HandleShortcut(object sender, KeyEventArgs e)
    {
        var search = Keyboard.Modifiers == ModifierKeys.Control && e.Key == Key.F;
        var back = e.Key == Key.BrowserBack || (e.SystemKey == Key.Left && Keyboard.Modifiers == ModifierKeys.Alt);
        if (ReadingOverlay.IsVisible)
        {
            if (_busy || search || back) e.Handled = true;
            return;
        }
        if (search)
        {
            if (CurrentPage != LibraryPageKind.Thoughts || !ThoughtsPage.FocusSearch())
            {
                GlobalSearchBox.Focus();
                GlobalSearchBox.SelectAll();
            }
            e.Handled = true;
        }
        else if (back && !_busy && _navigation.BackPage is not null)
        {
            GoBack();
            e.Handled = true;
        }
    }

    public async Task InitializeLibraryAsync()
    {
        if (_initialized) return;
        await _library.InitializeAsync();
        await ReloadWorksAndTagsAsync();
        await RefreshDashboardAsync();
        _initialized = true;
        _ = LibraryPage.PrepareStartupCoversAsync();
        _ = PrepareSectionsAsync();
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
        catch (WorkRefreshException error)
        {
            MessageBox.Show(this, error.InnerException!.Message, error.Message, MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        catch (Exception exception) { MessageBox.Show(this, exception.Message, errorTitle, MessageBoxButton.OK, MessageBoxImage.Error); }
    }
}
