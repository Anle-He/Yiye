using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Yiye.Behaviors;
using Yiye.Controls;
using Yiye.Models;
using Yiye.Operations;
using Yiye.Presentation;

namespace Yiye.Tests;

public sealed partial class UiSmokeTests
{
    private static void AssertInlineCoverChange(TempDatabase context, string coverPath)
    {
        var library = new LibraryApplication(context.Database);
        var work = new MediaWork { Title = "换封面交互检查", Kind = "book" };
        library.AddWorkAsync(work).GetAwaiter().GetResult();
        Task.Run(() => library.Covers.AddCoversAsync(work.Id, [coverPath, coverPath])).GetAwaiter().GetResult();
        library.SaveCompletionAsync(new MediaExperience { WorkId = work.Id, CompletedOn = new DateOnly(2026, 1, 1),
                Allure = 3, Immersion = 4, Rationality = 5, Illumination = 4 },
            editing: false).GetAwaiter().GetResult();
        var covers = library.Covers.GetCoversAsync(work.Id).GetAwaiter().GetResult();
        var window = new MainWindow(library);
        try
        {
            window.InitializeLibraryAsync().GetAwaiter().GetResult();
            window.Show();
            window.OpenWorkAsync(work.Id).GetAwaiter().GetResult();
            window.UpdateLayout();
            var toggle = (ToggleButton)window.DetailView.FindName("ChangeCoverToggle");
            var panel = (Border)window.DetailView.FindName("CoverPickerPanel");
            var picker = (ItemsControl)window.DetailView.FindName("CoverChoices");
            Assert.True(toggle.IsVisible);
            Assert.False(panel.IsVisible);
            toggle.IsChecked = true;
            window.UpdateLayout();
            Assert.True(panel.IsVisible);
            var choices = Descendants(picker).OfType<Button>().ToArray();
            Assert.Equal(2, choices.Length);
            var coverPlate = (FrameworkElement)window.DetailView.FindName("CoverPlate");
            var compactPickerWidth = panel.ActualWidth;
            void AssertPickerAlignment()
            {
                var coverLeft = window.DetailView.CoverAnchor!.TranslatePoint(new Point(), coverPlate).X;
                Assert.InRange(Math.Abs(panel.TranslatePoint(new Point(), coverPlate).X - coverLeft), 0, 2);
                Assert.InRange(panel.ActualWidth, 1, coverPlate.ActualWidth / 2);
            }
            AssertPickerAlignment();
            var originalWidth = window.Width;
            window.Width = window.MinWidth;
            window.UpdateLayout();
            AssertPickerAlignment();
            window.Width = originalWidth;
            window.UpdateLayout();
            var originalRecord = window.DetailView.CompletedExperiences.Single();
            var originalImage = window.DetailView.CoverImageSource;
            var originalOverview = window.HomeView.Overview;
            ClickVisible(choices[1]);
            DrainDispatcher(window.Dispatcher);
            Assert.True(panel.IsVisible);
            Assert.Same(choices[1], Descendants(picker).OfType<Button>().Last());
            Assert.Same(originalRecord, window.DetailView.CompletedExperiences.Single());
            Assert.NotSame(originalImage, window.DetailView.CoverImageSource);
            Assert.Equal(covers[1].FilePath, window.DetailView.Work!.PrimaryCoverPath);
            Assert.Equal(covers[1].Id, library.Covers.GetCoversAsync(work.Id).GetAwaiter().GetResult()[0].Id);
            Assert.Equal("封面 2（主封面）", System.Windows.Automation.AutomationProperties.GetName(choices[1]));
            window.GoBack();
            window.UpdateLayout();
            Assert.Same(originalOverview, window.HomeView.Overview);
            Assert.Equal(covers[1].FilePath, Assert.Single(originalOverview.TopBooks).PrimaryCoverPath);
            var recent = Assert.Single(Descendants(window.HomeView).OfType<Image>(),
                image => image.Name == "RecentCoverImage" && image.DataContext is ShowcaseCard card && card.WorkId == work.Id);
            Assert.Equal(covers[1].FilePath, ShelfCoverLoading.GetPath(recent));
            WaitForCoverRequests([recent]);
            var dashboardCover = CoverMotion.Find(window.HomeView, work.Id);
            Assert.NotNull(dashboardCover);
            Assert.Equal(covers[1].FilePath, Assert.IsType<ShowcaseCard>(dashboardCover.DataContext).PrimaryCoverPath);
            window.OpenWorkAsync(work.Id).GetAwaiter().GetResult();
            Assert.Equal(covers[1].FilePath, window.DetailView.Work!.PrimaryCoverPath);
            Assert.False(panel.IsVisible);

            var manyCovers = Enumerable.Range(0, 20).Select(index => new WorkCover
            {
                WorkId = work.Id,
                FileName = covers[1].FileName,
                FilePath = covers[1].FilePath,
                SortOrder = index
            }).ToArray();
            window.DetailView.RenderCovers(window.DetailView.Work, manyCovers);
            toggle.IsChecked = true;
            window.UpdateLayout();
            var wrappedChoices = Descendants(picker).OfType<Button>().ToArray();
            Assert.Equal(20, wrappedChoices.Length);
            Assert.InRange(panel.ActualWidth, compactPickerWidth + 1, coverPlate.ActualWidth);
            Assert.True(wrappedChoices[^1].TranslatePoint(new Point(), picker).Y >
                        wrappedChoices[0].TranslatePoint(new Point(), picker).Y);
        }
        finally { window.Close(); }
    }

    private static void AssertCoverSaveFinishesBeforeClosing(TempDatabase context, Application application)
    {
        var work = new MediaWork { Title = "cover-save-close", Kind = "book" };
        context.Works.AddWorkAsync(work).GetAwaiter().GetResult();
        var imagePath = Path.Combine(context.Root, "cover-save.png");
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(BitmapSource.Create(1, 1, 96, 96,
            PixelFormats.Bgr24, null, new byte[] { 0, 0, 0 }, 3)));
        using (var output = File.Create(imagePath)) encoder.Save(output);

        var window = new ManageCoversWindow(context.Covers, work);
        var previousContext = SynchronizationContext.Current;
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(application.Dispatcher));
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var execute = typeof(ManageCoversWindow).GetMethod("ExecuteAndReloadAsync",
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!;
        try
        {
            window.Show();
            Func<Task> save = async () =>
            {
                await release.Task;
                await context.Covers.AddCoversAsync(work.Id, new[] { imagePath });
            };
            var operation = (Task)execute.Invoke(window, new object[] { save, "save failed" })!;
            Assert.False(window.IsEnabled);
            window.Close();
            Assert.True(window.IsVisible);
            Assert.False(window.HasChanges);

            var secondActionRan = false;
            Func<Task> secondAction = () => { secondActionRan = true; return Task.CompletedTask; };
            ((Task)execute.Invoke(window, new object[] { secondAction, "save failed" })!).GetAwaiter().GetResult();
            Assert.False(secondActionRan);

            release.SetResult();
            var frame = new DispatcherFrame();
            var timeout = new DispatcherTimer { Interval = TimeSpan.FromSeconds(10) };
            timeout.Tick += (_, _) => frame.Continue = false;
            timeout.Start();
            _ = operation.ContinueWith(_ => application.Dispatcher.BeginInvoke(new Action(() => frame.Continue = false)));
            Dispatcher.PushFrame(frame);
            timeout.Stop();
            Assert.True(operation.IsCompleted);
            operation.GetAwaiter().GetResult();
            Assert.True(window.HasChanges);
            Assert.True(window.IsEnabled);
            Assert.Single(window.Covers);
            Assert.Single(context.Covers.GetCoversAsync(work.Id).GetAwaiter().GetResult());
            AssertCoverPreviewKeyboardNavigation(window);
            window.Close();
            Assert.False(window.IsVisible);
        }
        finally
        {
            release.TrySetResult();
            window.Close();
            SynchronizationContext.SetSynchronizationContext(previousContext);
        }
    }

    private static void AssertCoverPreviewKeyboardNavigation(ManageCoversWindow window)
    {
        window.UpdateLayout();
        var previewButton = Assert.Single(Descendants(window).OfType<Button>(),
            button => System.Windows.Automation.AutomationProperties.GetName(button) == "查看封面大图");
        var overlay = Assert.IsType<Grid>(Find(window, "PreviewOverlay"));
        var gallery = Assert.IsType<Grid>(Find(window, "GalleryBody"));
        var closeButton = Assert.IsAssignableFrom<Button>(Find(window, "ClosePreviewButton"));
        var image = Assert.IsType<Image>(Find(window, "PreviewImage"));
        Assert.True(previewButton.Focus());
        Assert.Same(previewButton, Keyboard.FocusedElement);
        SaveSnapshot(window, "cover-gallery-populated.png");

        previewButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        window.UpdateLayout();
        Assert.Equal(Visibility.Visible, overlay.Visibility);
        Assert.False(gallery.IsEnabled);
        Assert.NotNull(image.Source);
        Assert.Same(closeButton, Keyboard.FocusedElement);
        SaveSnapshot(window, "cover-preview.png");

        var escape = new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(closeButton), Environment.TickCount, Key.Escape)
        { RoutedEvent = Keyboard.PreviewKeyDownEvent };
        closeButton.RaiseEvent(escape);
        window.UpdateLayout();
        Assert.True(escape.Handled);
        Assert.Equal(Visibility.Collapsed, overlay.Visibility);
        Assert.True(gallery.IsEnabled);
        Assert.Null(image.Source);
        Assert.Same(previewButton, Keyboard.FocusedElement);
    }

    private static void AssertCoverLoadFailure(TempDatabase context, Application application)
    {
        using var connection = new Microsoft.Data.Sqlite.SqliteConnection(context.Database.ConnectionString);
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "ALTER TABLE work_covers RENAME TO unavailable_covers;";
        command.ExecuteNonQuery();
        var window = new ManageCoversWindow(context.Covers, new MediaWork { Title = "load-failure", Kind = "book" });
        var previousContext = SynchronizationContext.Current;
        Exception? unhandled = null;
        DispatcherUnhandledExceptionEventHandler handler = (_, e) => { unhandled = e.Exception; e.Handled = true; };
        application.DispatcherUnhandledException += handler;
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(application.Dispatcher));
        try
        {
            window.RaiseEvent(new RoutedEventArgs(FrameworkElement.LoadedEvent));
            var frame = new DispatcherFrame();
            application.Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, new Action(() => frame.Continue = false));
            Dispatcher.PushFrame(frame);
            Assert.Null(unhandled);
            var loadError = (TextBlock)Find(window, "CoverLoadError");
            Assert.Equal(Visibility.Visible, loadError.Visibility);
            Assert.StartsWith("无法加载封面：", loadError.Text);
            Assert.Equal(Visibility.Collapsed, ((FrameworkElement)Find(window, "EmptyState")).Visibility);
            Assert.Equal(Visibility.Collapsed, ((FrameworkElement)Find(window, "CoverScroll")).Visibility);

            command.CommandText = "ALTER TABLE unavailable_covers RENAME TO work_covers;";
            command.ExecuteNonQuery();
            window.RaiseEvent(new RoutedEventArgs(FrameworkElement.LoadedEvent));
            Assert.Equal(Visibility.Visible, ((FrameworkElement)Find(window, "EmptyState")).Visibility);
            Assert.Equal(Visibility.Collapsed, loadError.Visibility);
        }
        finally
        {
            application.DispatcherUnhandledException -= handler;
            SynchronizationContext.SetSynchronizationContext(previousContext);
            window.Close();
        }
    }

    private static void AssertLibraryCoverLoading(TempDatabase context, string coverPath)
    {
        var coldPath = Path.Combine(context.Root, "cold-library-cover.png");
        File.Copy(coverPath, coldPath);
        var covered = new MediaWork { Title = "Available cover", Kind = "book", PrimaryCoverPath = coldPath };
        var broken = new MediaWork { Title = "Missing file", Kind = "book", PrimaryCoverPath = coldPath + ".missing" };
        var noCover = new MediaWork { Title = "No cover", Kind = "book" };
        var view = new Yiye.Views.LibraryView();
        view.SetWorks([covered, broken, noCover]);
        var host = new Window { Content = view, Width = 900, Height = 650, ShowActivated = false, ShowInTaskbar = false };
        try
        {
            host.Show();
            host.UpdateLayout();
            Button Tile(MediaWork work) => Assert.Single(WorkTiles(view),
                item => item.DataContext is WorkCard card && card.Id == work.Id);
            Image Cover(MediaWork work) => Assert.Single(Descendants(Tile(work)).OfType<Image>(), image => image.Name == "ShelfCover");
            bool ShowsFallback(MediaWork work) => Assert.Single(Descendants(Tile(work)).OfType<TextBlock>(),
                label => label.Name == "ShelfCoverFallbackGlyph").IsVisible;
            Rect Bounds(MediaWork work) => Tile(work).TransformToAncestor(view).TransformBounds(new Rect(Tile(work).RenderSize));

            var firstCover = Cover(covered);
            Assert.True(ShelfCoverLoading.GetIsPending(firstCover));
            Assert.Null(firstCover.Source);
            Assert.False(ShowsFallback(covered));
            Assert.False(ShowsFallback(broken));
            Assert.True(ShowsFallback(noCover));
            var firstBounds = Bounds(covered);

            WaitForCoverRequests([firstCover, Cover(broken)]);
            host.UpdateLayout();
            Assert.NotNull(firstCover.Source);
            Assert.False(ShowsFallback(covered));
            Assert.True(ShowsFallback(broken));
            Assert.Equal(firstBounds, Bounds(covered));

            view.SetFilter("book", "Available");
            host.UpdateLayout();
            var cachedCover = Cover(covered);
            Assert.Same(firstCover.Source, cachedCover.Source);
            Assert.False(ShelfCoverLoading.GetIsPending(cachedCover));

            var screenPath = Path.Combine(context.Root, "screen-library-cover.png");
            File.Copy(coverPath, screenPath);
            var screen = new MediaWork { Title = "Screen", Kind = "screen", PrimaryCoverPath = screenPath };
            view.ClearFilters();
            view.SetWorks([covered, screen]);
            host.UpdateLayout();
            var bookTile = Tile(covered);
            var screenCover = Cover(screen);
            Assert.True(ShelfCoverLoading.GetIsPending(screenCover));

            // Switch again before the queued cover decodes have a chance to run.
            void Choose(string kind)
            {
                var button = Assert.IsType<Button>(view.FindName(kind + "FilterButton"));
                button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                host.UpdateLayout();
            }
            foreach (var kind in new[] { "Book", "Screen", "All", "Book", "Screen" }) Choose(kind);
            var screenTile = Assert.Single(WorkTiles(view));
            Assert.False(bookTile.Focus());
            Assert.Same(screenCover, Cover(screen));
            WaitForCoverRequests([screenCover]);
            Assert.NotNull(screenCover.Source);
            Assert.NotSame(firstCover.Source, screenCover.Source);
            Assert.Equal(screenPath, ShelfCoverLoading.GetPath(screenCover));
            Assert.Equal(screen.Title, System.Windows.Automation.AutomationProperties.GetName(screenTile));
            string? opened = null;
            view.WorkRequested += id => opened = id;
            screenTile.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.Equal(screen.Id, opened);

            // The month changes from one preview to two and back, using the same front slot.
            view.SetMonthView(true);
            host.UpdateLayout();
            Image[] Previews() => Descendants(view).OfType<Image>()
                .Where(image => image.Name == "MonthCover" && image.IsVisible).ToArray();
            var front = Assert.Single(Previews());
            Assert.Same(screenCover.Source, front.Source);
            Choose("All");
            Assert.Equal(2, Previews().Length);
            Assert.Same(front, Previews()[^1]);
            Assert.Same(firstCover.Source, front.Source);
            Choose("Screen");
            Assert.Same(front, Assert.Single(Previews()));
            Assert.Same(screenCover.Source, front.Source);
            Assert.False(ShelfCoverLoading.GetIsPending(front));

            view.SetMonthView(false);
            host.UpdateLayout();
            var current = Cover(screen);
            var uncached = Path.Combine(context.Root, "superseded-cover.png");
            File.Copy(coverPath, uncached);
            view.SetWorks([new MediaWork { Id = screen.Id, Title = screen.Title, Kind = "screen", PrimaryCoverPath = uncached }]);
            host.UpdateLayout();
            Assert.True(ShelfCoverLoading.GetIsPending(current));
            var changed = new MediaWork { Id = screen.Id, Title = "Updated", Kind = "screen", PrimaryCoverPath = coldPath };
            view.SetWorks([changed]);
            host.UpdateLayout();
            DrainDispatcher(view.Dispatcher);
            Assert.Same(current, Cover(changed));
            Assert.False(ShelfCoverLoading.GetIsPending(current));
            Assert.Equal(changed.Title, System.Windows.Automation.AutomationProperties.GetName(Tile(changed)));
            Assert.Same(firstCover.Source, Cover(changed).Source);
            view.SetWorks([]);
            Assert.Empty(((Panel)view.FindName("WorkList")).Children);
        }
        finally { host.Close(); }
    }

    private static void AssertStartupCoverPreloadIsReleased(TempDatabase context, string coverPath)
    {
        var warmPath = Path.Combine(context.Root, "warm-library-cover.png");
        File.Copy(coverPath, warmPath);
        var view = new Yiye.Views.LibraryView { Visibility = Visibility.Collapsed };
        view.SetWorks([new MediaWork { Title = "Warm cover", Kind = "book", PrimaryCoverPath = warmPath }]);
        var host = new Window { Content = view, Width = 900, Height = 650, ShowActivated = false, ShowInTaskbar = false };
        try
        {
            host.Show();
            const System.Reflection.BindingFlags members = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
            var preload = (Task)view.GetType().GetMethod("PrepareStartupCoversAsync", members)!.Invoke(view, null)!;
            var frame = new DispatcherFrame();
            var timeout = new DispatcherTimer { Interval = TimeSpan.FromSeconds(5) };
            timeout.Tick += (_, _) => frame.Continue = false;
            _ = preload.ContinueWith(_ => view.Dispatcher.InvokeAsync(() => frame.Continue = false), TaskScheduler.Default);
            timeout.Start();
            Dispatcher.PushFrame(frame);
            timeout.Stop();
            Assert.True(preload.IsCompletedSuccessfully, "Startup cover preloading did not complete.");
            var retained = (List<BitmapSource>)view.GetType().GetField("_startupCovers", members)!.GetValue(view)!;
            var warmed = Assert.Single(retained);

            view.Visibility = Visibility.Visible;
            host.UpdateLayout();
            var cover = Assert.Single(Descendants(view).OfType<Image>(), image => image.Name == "ShelfCover");
            WaitForCoverRequests([cover]);
            view.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
            Assert.Same(warmed, cover.Source);
            Assert.Empty(retained);
        }
        finally { host.Close(); }
    }
}
