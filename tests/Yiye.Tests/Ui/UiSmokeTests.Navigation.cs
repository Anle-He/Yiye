using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using Yiye.Controls;
using Yiye.Models;
using Yiye.Operations;
using Yiye.Presentation;

namespace Yiye.Tests;

public sealed partial class UiSmokeTests
{
    private static void AssertSharedShell(MainWindow window, string selectedButton)
    {
        var divider = Assert.IsType<Border>(window.FindName("ShellToolbarDivider"));
        var navigation = Assert.IsType<StackPanel>(window.FindName("ShellNavigation"));
        var selected = Assert.IsType<Button>(window.FindName(selectedButton));
        Assert.True(divider.IsVisible);
        Assert.True(navigation.IsVisible);
        var buttons = navigation.Children.OfType<Button>().ToArray();
        Assert.Equal(4, buttons.Select(button => Assert.IsType<LibraryPageKind>(button.Tag)).Distinct().Count());
        Assert.Same(selected, Assert.Single(buttons, Selector.GetIsSelected));
        var toolbar = (Grid)window.FindName("ShellToolbar");
        var search = (TextBox)window.FindName("GlobalSearchBox");
        var add = (Button)window.FindName("GlobalAddWorkButton");
        AssertWithin(search, toolbar);
        AssertWithin(add, toolbar);
        AssertNoOverlap([navigation, search, add], toolbar);
    }

    private static void AssertExplicitWorkSelection(TempDatabase context)
    {
        var book = new MediaWork { Title = "existing-book", Kind = "book" };
        var screen = new MediaWork { Title = "new-screen", Kind = "screen" };
        context.Works.AddWorkAsync(book).GetAwaiter().GetResult();
        context.Works.AddWorkAsync(screen).GetAwaiter().GetResult();
        var library = new LibraryApplication(context.Database);
        var window = new MainWindow(library);
        try
        {
            window.InitializeLibraryAsync().GetAwaiter().GetResult();
            foreach (var (kind, target) in new[] { ("book", screen), ("screen", book), ("book", book) })
            {
                window.LibraryView.SetFilter(kind, "");
                window.OpenWorkAsync(target.Id).GetAwaiter().GetResult();
                Assert.Equal(target.Id, window.DetailView.Work!.Id);
                Assert.Equal(target.Title, ((TextBlock)Find(window, "DetailTitleText")).Text);
                Assert.Equal(kind, window.LibraryView.Selection.Kind);
            }
            var originalOverview = window.HomeView.Overview;
            var experience = new MediaExperience { WorkId = book.Id, CompletedOn = new DateOnly(2026, 10, 1),
                Allure = 3, Immersion = 5, Rationality = 5, Illumination = 5 };
            window.ApplyChangeAsync(library.SaveCompletionAsync(experience, editing: false).GetAwaiter().GetResult()).GetAwaiter().GetResult();
            Assert.Equal(book.Id, window.DetailView.Work!.Id);
            Assert.Single(window.DetailView.CompletedExperiences);
            Assert.Same(originalOverview, window.HomeView.Overview);
            window.ApplyChangeAsync(library.DeleteWorkAsync(screen.Id).GetAwaiter().GetResult()).GetAwaiter().GetResult();
            Assert.Equal(book.Id, window.DetailView.Work.Id);
            window.ShowLibrary();
            Assert.Equal(LibraryPageKind.Library, window.CurrentPage);
            Assert.Null(window.DetailView.Work);
            Assert.Same(originalOverview, window.HomeView.Overview);
            window.ShowHomeAsync().GetAwaiter().GetResult();
            Assert.Equal(LibraryPageKind.Home, window.CurrentPage);
            Assert.Equal("1", ((TextBlock)Find(window, "DashboardBookCountText")).Text);
            Assert.Equal("0", ((TextBlock)Find(window, "DashboardScreenCountText")).Text);
            Assert.Equal(book.Id, Assert.Single(window.HomeView.Overview.TopBooks).WorkId);
        }
        finally { window.Close(); }
    }

    private static void AssertNavigationAndAdaptiveLayout(TempDatabase context)
    {
        var works = Enumerable.Range(1, 32).Select(index => new MediaWork
            { Title = $"navigation-{index:00}", Kind = "book", Subtitle = index == 1 ? "康熙废储与正史虚构" : null,
              Author = index == 1 ? "孙立天" : null }).ToArray();
        foreach (var work in works)
        {
            context.Works.AddWorkAsync(work).GetAwaiter().GetResult();
            context.Experiences.AddExperienceAsync(new MediaExperience
            {
                WorkId = work.Id, CompletedOn = new DateOnly(2026, 9, 20),
                Allure = 3, Immersion = 4, Rationality = 5, Illumination = 4
            }).GetAwaiter().GetResult();
        }
        // Exercise motion with an actual cover, and navigation without one.
        var imagePath = Path.Combine(context.Root, "cover-save.png");
        context.Covers.AddCoversAsync(works[0].Id, new[] { imagePath }).GetAwaiter().GetResult();
        var window = new MainWindow(new LibraryApplication(context.Database));
        try
        {
            window.InitializeLibraryAsync().GetAwaiter().GetResult();
            window.Show();
            window.Width = 1280; window.Height = 800;
            window.ShowHomeAsync().GetAwaiter().GetResult();
            var search = (TextBox)Find(window, "GlobalSearchBox");
            search.Text = "navigation";
            search.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(search),
                Environment.TickCount, Key.Enter) { RoutedEvent = Keyboard.KeyDownEvent });
            window.UpdateLayout();
            Assert.Equal(LibraryPageKind.Library, window.CurrentPage);
            Assert.Equal("navigation", window.LibraryView.Selection.Query);
            Assert.Equal("all", window.LibraryView.Selection.Kind);
            Assert.Equal(works.Select(work => work.Id).Order(), window.LibraryView.VisibleWorks.Select(work => work.Id).Order());
            Assert.True(search.IsKeyboardFocused);
            window.LibraryView.SetFilter("book", "navigation");
            window.LibraryView.OpenMonth("2026-09");
            window.UpdateLayout();
            var cover = Descendants(window.LibraryView).OfType<Image>().Single(image =>
                image.IsVisible && image.Name == "ShelfCover" && image.DataContext is WorkCard card && card.Id == works[0].Id);
            var coverDeadline = System.Diagnostics.Stopwatch.StartNew();
            while (cover.Source is null && coverDeadline.Elapsed < TimeSpan.FromSeconds(3))
            {
                DrainDispatcher(window.Dispatcher);
                Thread.Sleep(5);
            }
            Assert.NotNull(cover.Source);
            window.OpenWorkAsync(works[0].Id).GetAwaiter().GetResult();
            var transitionLayer = (Canvas)window.FindName("CoverTransitionLayer");
            var ring = (ScoreRing)Find(window, "DetailScoreRing");
            Assert.Equal(SystemParameters.ClientAreaAnimation, ring.HasAnimatedProperties);
            if (SystemParameters.ClientAreaAnimation)
            {
                var movingCover = Assert.IsType<Image>(Assert.Single(transitionLayer.Children.Cast<UIElement>()));
                Assert.IsType<TransformGroup>(movingCover.RenderTransform);
                Assert.False(DependencyPropertyHelper.GetValueSource(movingCover, FrameworkElement.WidthProperty).IsAnimated);
                Assert.False(DependencyPropertyHelper.GetValueSource(movingCover, FrameworkElement.HeightProperty).IsAnimated);
            }
            SettleAnimations();
            Assert.Empty(transitionLayer.Children.Cast<UIElement>());
            AssertScrollAccess((ScrollViewer)Find(window, "DetailScroll"));
            Assert.NotNull(window.DetailView.CoverImageSource);
            Assert.True(System.Windows.Controls.Primitives.Selector.GetIsSelected((Button)Find(window, "LibraryButton")));
            Assert.Contains("2026", ((Button)Find(window, "BackButton")).Content.ToString());
            window.GoBack();
            Assert.Equal(LibraryPageKind.Library, window.CurrentPage);
            Assert.Equal("2026-09", window.LibraryView.Selection.ExpandedMonthKey);
            Assert.Equal("navigation", window.LibraryView.Selection.Query);
            Assert.Equal("book", window.LibraryView.Selection.Kind);
            var list = (Panel)Find(window, "WorkList");
            window.UpdateLayout();
            Assert.All(WorkTiles(list), tile => AssertWithin(tile, list));
            Assert.True(window.LibraryView.PageCount > 1);
            window.LibraryView.SetPage(window.LibraryView.PageCount - 1);
            window.UpdateLayout();
            var pageIndex = window.LibraryView.PageIndex;
            var pageWork = window.LibraryView.PageWorks[^1];
            window.OpenWorkAsync(pageWork.Id).GetAwaiter().GetResult();
            window.GoBack(); window.UpdateLayout();
            DrainDispatcher(window.Dispatcher);
            Assert.Equal(pageIndex, window.LibraryView.PageIndex);
            Assert.True(WorkTiles(list).Any(item =>
                item.DataContext is WorkCard card && card.Id == pageWork.Id && item.IsKeyboardFocusWithin),
                "Returning from a work should restore focus to that work in its library group.");

            window.OpenWorkAsync(works[0].Id).GetAwaiter().GetResult();
            window.Width = 980; window.Height = 640; window.UpdateLayout();
            AssertDetailActions(window);
            SettleAnimations(milliseconds: 650);
            Assert.True(window.DetailView.IsCompact);
            var compactDetailScroll = (ScrollViewer)Find(window, "DetailScroll");
            Assert.InRange(compactDetailScroll.ScrollableHeight, 0, 1);
            AssertWithin((FrameworkElement)Find(window, "SummarySurface"), compactDetailScroll);
            SaveSnapshot(window, "navigation-detail-compact.png");
            window.Width = 1400; window.Height = 900; window.UpdateLayout();
            AssertDetailActions(window);
            SettleAnimations();
            Assert.False(window.DetailView.IsCompact);
            SaveSnapshot(window, "navigation-detail-wide.png");
            ClickVisible((Button)Find(window, "GlobalSearchClearButton"));
            window.GoBack();
            DrainDispatcher(window.Dispatcher);
            Assert.Equal(LibraryPageKind.Library, window.CurrentPage);
            Assert.Empty(window.LibraryView.Selection.Query);
            Assert.Equal("book", window.LibraryView.Selection.Kind);
            window.ShowHomeAsync().GetAwaiter().GetResult();
            window.OpenWorkAsync(works[1].Id).GetAwaiter().GetResult();
            Assert.Equal("返回首页", ((Button)Find(window, "BackButton")).Content);
            Assert.True(System.Windows.Controls.Primitives.Selector.GetIsSelected((Button)Find(window, "HomeButton")));
            window.GoBack();
            Assert.Equal(LibraryPageKind.Home, window.CurrentPage);
        }
        finally { window.Close(); }

        var dialog = new AddExperienceWindow(works[0].Id, "book", new MediaExperience { WorkId = works[0].Id, CompletedOn = new DateOnly(2026, 9, 20) });
        try
        {
            dialog.Show(); dialog.Width = 920; dialog.Height = 650; dialog.UpdateLayout();
            var rating = (FrameworkElement)dialog.FindName("RatingSection");
            var notes = (FrameworkElement)dialog.FindName("NotesSection");
            Assert.Equal(2, Grid.GetColumn(rating));
            var viewport = (ScrollViewer)dialog.FindName("FormScroll");
            var bounds = notes.TransformToAncestor(viewport).TransformBounds(new Rect(notes.RenderSize));
            Assert.True(bounds.Bottom <= viewport.ActualHeight + 1, $"Summary must be visible: bottom={bounds.Bottom}, viewport={viewport.ActualHeight}");
            ((TextBox)dialog.FindName("NotesBox")).Text = "保留这一次的总结";
            var allure = Assert.IsType<RatingWheel>(dialog.FindName("AllureWheel"));
            allure.Value = 3;
            SettleAnimations();
            AssertWheelCentered(allure);
            SaveSnapshot(dialog, "completion-wide.png");
            dialog.Width = 580; dialog.Height = 600; dialog.UpdateLayout();
            Assert.Equal(0, Grid.GetColumn(rating));
            Assert.Equal(1, Grid.GetRow(rating));
            Assert.Equal("保留这一次的总结", ((TextBox)dialog.FindName("NotesBox")).Text);
            Assert.Equal(3, allure.Score);
            AssertWheelCentered(allure);
            Assert.True(((Button)dialog.FindName("SaveButton")).IsVisible);
            SaveSnapshot(dialog, "completion-narrow.png");
        }
        finally { dialog.Close(); }
    }
}
