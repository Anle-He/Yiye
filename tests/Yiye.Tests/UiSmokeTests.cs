using System.Diagnostics;
using System.Runtime.ExceptionServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Yiye.Behaviors;
using Yiye.Models;
using Yiye.Operations;

namespace Yiye.Tests;

public sealed partial class UiSmokeTests
{
    [Fact]
    [Trait("Category", "Manual")]
    public async Task CoreWindowInteractionsAndAdaptiveLayoutsPreserveLibraryBehavior()
    {
        await using var context = await TempDatabase.CreateAsync();
        await using var coverContext = await TempDatabase.CreateAsync();
        await using var tagContext = await TempDatabase.CreateAsync();
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                var application = new Yiye.App(launchWindow: false);
                application.InitializeComponent();
                var mainWindow = new MainWindow(new LibraryApplication(context.Database));
                var layoutCover = Path.Combine(context.Root, "layout-cover.png");
                var layoutEncoder = new PngBitmapEncoder();
                layoutEncoder.Frames.Add(BitmapFrame.Create(BitmapSource.Create(2, 3, 96, 96,
                    PixelFormats.Bgr24, null, Enumerable.Repeat((byte)120, 18).ToArray(), 6)));
                using (var output = File.Create(layoutCover)) layoutEncoder.Save(output);
                AssertInlineCoverChange(coverContext, layoutCover);
                AssertExperienceRatingTemplate(mainWindow);
                AssertDashboardLayout(mainWindow, layoutCover);
                AssertDetailLayout(context, layoutCover);
                AssertLibraryCoverLoading(context, layoutCover);
                AssertStartupCoverPreloadIsReleased(context, layoutCover);
                AssertWorkTagFlow(tagContext);
                AssertLibraryLayout(context, layoutCover);
                AssertMonthFiltering();
                AssertCompactTagAndMonthLayout();
                var addWork = new AddWorkWindow();
                var addExperience = new AddExperienceWindow("ui-test", "screen");
                var completedOn = Assert.IsType<DatePicker>(addExperience.FindName("CompletedOnPicker"));
                Assert.NotNull(completedOn.SelectedDate);
                var dateError = Assert.IsType<TextBlock>(addExperience.FindName("DateError"));
                var saveButton = Assert.IsAssignableFrom<Button>(addExperience.FindName("SaveButton"));
                var deleteButton = Assert.IsAssignableFrom<Button>(addExperience.FindName("DeleteButton"));
                Assert.Equal(Visibility.Collapsed, deleteButton.Visibility);
                completedOn.SelectedDate = null;
                saveButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Assert.Equal(Visibility.Visible, dateError.Visibility);
                Assert.Null(addExperience.Experience);

                var editExperience = new AddExperienceWindow("ui-test", "book", new MediaExperience
                {
                    WorkId = "ui-test",
                    CompletedOn = new DateOnly(2026, 8, 29),
                    Illumination = 4,
                    Notes = "保留原记录的感想"
                });
                Assert.Equal(Visibility.Visible, Assert.IsAssignableFrom<Button>(editExperience.FindName("DeleteButton")).Visibility);
                AssertEditedRatingsAreSaved(editExperience);
                editExperience.Close();

                var covers = new ManageCoversWindow(context.Covers, new Yiye.Models.MediaWork
                {
                    Id = "ui-cover-work",
                    Title = "ui-cover-test",
                    Kind = "book"
                });
                covers.Show();
                covers.UpdateLayout();
                Assert.True(covers.ActualWidth >= 720);
                Assert.True(covers.ActualHeight >= 540);
                SaveSnapshot(covers, "cover-gallery.png");
                covers.Close();

                SnapshotWindow(addWork, "add-work.png");
                SnapshotWindow(addExperience, "add-experience.png");
                addExperience.Show();
                addExperience.UpdateLayout();
                completedOn.SelectedDate = DateTime.Today;
                AssertInvalidCompletionDateIsRejected(addExperience);
                addExperience.Hide();

                AssertExplicitWorkSelection(context);
                AssertCoverLoadFailure(context, application);
                AssertCoverSaveFinishesBeforeClosing(context, application);
                AssertNavigationAndAdaptiveLayout(context);
                AssertThoughtsFlow(context);
                AssertFirstUseAndThoughtEditing();
                AssertThoughtsReturnPositions(context);
                AssertHistoricalCompletionAndMonthTransition();

                addExperience.Close();
                addWork.Close();
                mainWindow.Close();
                application.Shutdown();
            }
            catch (Exception exception)
            {
                failure = exception;
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();

        if (failure is not null)
        {
            ExceptionDispatchInfo.Capture(failure).Throw();
        }
    }

    private static void ClickVisible(Button button)
    {
        button.BringIntoView();
        button.UpdateLayout();
        Assert.True(button.IsVisible && button.IsEnabled, $"{button.Name}: {button.Content} must be available.");
        button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
    }

    private static void InteractWithDialog<TWindow>(Window owner, Button opener, Action<TWindow> interact) where TWindow : Window =>
        InteractWithDialog(owner, () => ClickVisible(opener), interact);

    private static void InteractWithDialog<TWindow>(Window owner, Action open, Action<TWindow> interact) where TWindow : Window
    {
        Exception? failure = null;
        var complete = false;
        var frame = new DispatcherFrame();
        var started = Environment.TickCount64;
        var timer = new DispatcherTimer(DispatcherPriority.ContextIdle) { Interval = TimeSpan.FromMilliseconds(20) };
        timer.Tick += (_, _) =>
        {
            var dialog = owner.OwnedWindows.OfType<TWindow>().SingleOrDefault();
            if (dialog is null && Environment.TickCount64 - started < 5000) return;
            timer.Stop();
            try
            {
                Assert.NotNull(dialog);
                Assert.True(dialog.IsVisible);
                dialog.UpdateLayout();
                interact(dialog);
                Assert.False(dialog.IsVisible, "The interaction must save or cancel the dialog.");
            }
            catch (Exception exception) { failure = exception; }
            finally
            {
                if (dialog?.IsVisible == true) dialog.Close();
                complete = true;
                frame.Continue = false;
            }
        };
        timer.Start();
        try
        {
            open();
            if (!complete) Dispatcher.PushFrame(frame);
            DrainDispatcher(owner.Dispatcher);
            owner.UpdateLayout();
        }
        finally { timer.Stop(); }
        if (failure is not null) ExceptionDispatchInfo.Capture(failure).Throw();
    }

    private static void DrainDispatcher(Dispatcher dispatcher)
    {
        var frame = new DispatcherFrame();
        dispatcher.BeginInvoke(DispatcherPriority.ContextIdle, new Action(() => frame.Continue = false));
        Dispatcher.PushFrame(frame);
    }

    private static void SettleAnimations(int milliseconds = 350)
    {
        var frame = new DispatcherFrame();
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(milliseconds) };
        timer.Tick += (_, _) => { timer.Stop(); frame.Continue = false; };
        timer.Start();
        Dispatcher.PushFrame(frame);
    }

    private static void WaitForCoverRequests(Image[] covers)
    {
        var elapsed = Stopwatch.StartNew();
        var frame = new DispatcherFrame();
        var timer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(15) };
        timer.Tick += (_, _) =>
        {
            if (covers.Any(ShelfCoverLoading.GetIsPending) && elapsed.Elapsed < TimeSpan.FromSeconds(5)) return;
            timer.Stop();
            frame.Continue = false;
        };
        timer.Start();
        Dispatcher.PushFrame(frame);
        Assert.All(covers, image => Assert.False(ShelfCoverLoading.GetIsPending(image), "Cover request did not settle."));
    }

    private static void SnapshotWindow(Window window, string fileName)
    {
        window.Show();
        window.UpdateLayout();
        SaveSnapshot(window, fileName);
        window.Hide();
    }

    private static void AssertScrollAccess(ScrollViewer scroll)
    {
        Assert.True(scroll.ViewportWidth > 0 && scroll.ViewportHeight > 0, "The content viewport must be visible.");
        Assert.True(scroll.ExtentWidth <= scroll.ViewportWidth + 1,
            $"Content must fit horizontally: extent={scroll.ExtentWidth}, viewport={scroll.ViewportWidth}.");
        scroll.ScrollToBottom();
        scroll.UpdateLayout();
        Assert.InRange(Math.Abs(scroll.VerticalOffset - scroll.ScrollableHeight), 0, 1);
        scroll.ScrollToTop();
        scroll.UpdateLayout();
        Assert.InRange(scroll.VerticalOffset, 0, 1);
    }

    private static void AssertWithin(FrameworkElement element, FrameworkElement container, bool vertical = true)
    {
        Assert.True(element.ActualWidth > 0 && element.ActualHeight > 0, $"{element.Name} must be rendered.");
        var bounds = element.TransformToAncestor(container).TransformBounds(new Rect(element.RenderSize));
        Assert.True(bounds.Left >= -0.5 && bounds.Right <= container.ActualWidth + 0.5,
            $"{element.Name} exceeds horizontal bounds: {bounds}, container width={container.ActualWidth}.");
        if (vertical)
            Assert.True(bounds.Top >= -0.5 && bounds.Bottom <= container.ActualHeight + 0.5,
                $"{element.Name} must be reachable within the viewport: {bounds}, container height={container.ActualHeight}.");
    }

    private static void AssertNoOverlap(IEnumerable<FrameworkElement> elements, FrameworkElement container)
    {
        var bounds = elements.Select(element => element.TransformToAncestor(container)
            .TransformBounds(new Rect(element.RenderSize))).ToArray();
        for (var first = 0; first < bounds.Length; first++)
            for (var second = first + 1; second < bounds.Length; second++)
            {
                var intersection = Rect.Intersect(bounds[first], bounds[second]);
                Assert.True(intersection.IsEmpty || intersection.Width <= 0.5 || intersection.Height <= 0.5,
                    $"Items {first} and {second} overlap: {bounds[first]} and {bounds[second]}.");
            }
    }

    private static object Find(Window window, string name) => window is MainWindow main
        ? FindMain(main, name) : window.FindName(name) ?? throw new InvalidOperationException($"Missing control {name}");

    private static object FindMain(MainWindow window, string name) => window.FindName(name)
        ?? window.HomeView.FindName(name) ?? window.LibraryView.FindName(name) ?? window.DetailView.FindName(name)
        ?? (name == "DetailScroll" ? window.DetailView.DetailScroll : null)
        ?? throw new InvalidOperationException($"Missing control {name}");

    private static IEnumerable<DependencyObject> Descendants(DependencyObject parent)
    {
        for (var index = 0; index < VisualTreeHelper.GetChildrenCount(parent); index++)
        {
            var child = VisualTreeHelper.GetChild(parent, index);
            yield return child;
            foreach (var descendant in Descendants(child)) yield return descendant;
        }
    }

    private static void SaveSnapshot(FrameworkElement element, string fileName)
    {
        var directory = Environment.GetEnvironmentVariable("YIYE_UI_SNAPSHOT_DIR");
        if (string.IsNullOrWhiteSpace(directory))
        {
            directory = Environment.GetEnvironmentVariable("QUIETSHELF_UI_SNAPSHOT_DIR");
        }
        if (string.IsNullOrWhiteSpace(directory))
        {
            return;
        }

        Directory.CreateDirectory(directory);
        var bitmap = new RenderTargetBitmap(
            (int)Math.Ceiling(element.ActualWidth * 2),
            (int)Math.Ceiling(element.ActualHeight * 2),
            192, 192, PixelFormats.Pbgra32);
        bitmap.Render(element);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var stream = File.Create(Path.Combine(directory, fileName));
        encoder.Save(stream);
    }
}
