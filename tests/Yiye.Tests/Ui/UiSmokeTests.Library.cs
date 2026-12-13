using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using Yiye.Models;
using Yiye.Operations;
using Yiye.Presentation;

namespace Yiye.Tests;

public sealed partial class UiSmokeTests
{
    private static void AssertLibraryLayout(TempDatabase context, string coverPath)
    {
        var window = new MainWindow(new LibraryApplication(context.Database));
        window.ShowLibrary();
        var works = Enumerable.Range(0, 12).Select(index => new MediaWork
        {
            Title = index == 11 ? "走夜路请放声歌唱：一段较长的副题" : $"收藏作品 {index:00}",
            Kind = index < 9 ? "book" : "screen", PrimaryCoverPath = coverPath, AggregateRank = 2.4,
            ExperienceCount = 1, LatestActivityOn = new DateOnly(2026, 9, 18)
        }).ToList();
        window.LibraryView.SetWorks(works);
        var list = (ListBox)Find(window, "WorkList");
        var monthOverview = (ScrollViewer)Find(window, "MonthOverview");
        var nextPage = (Button)Find(window, "NextPageButton");
        var previousPage = (Button)Find(window, "PreviousPageButton");
        var root = (Grid)window.Content;
        window.Content = null;
        root.DataContext = window;
        root.Resources = window.Resources;
        double width = 1280, height = 800;
        void Layout()
        {
            for (var pass = 0; pass < 2; pass++)
            {
                root.Measure(new Size(width, height));
                root.Arrange(new Rect(0, 0, width, height));
                root.UpdateLayout();
            }
        }
        void AssertCurrentPage()
        {
            Assert.Equal(window.LibraryView.PageWorks.Select(work => work.Id).Order(),
                list.Items.OfType<WorkCard>().Select(work => work.Id).Order());
            var tiles = Descendants(list).OfType<ListBoxItem>().ToArray();
            Assert.Equal(window.LibraryView.PageWorks.Count, tiles.Length);
            var groups = list.Items.Groups!.Cast<CollectionViewGroup>().Where(group => group.ItemCount > 0).ToArray();
            Assert.Equal(window.LibraryView.PageWorks.Select(work => work.KindLabel).Distinct(), groups.Select(group => group.Name));
            var panels = Descendants(list).OfType<Border>()
                .Where(panel => panel.Name == "ShelfGroupPanel" && panel.ActualHeight > 0).ToArray();
            Assert.Equal(groups.Length, panels.Length);
            AssertNoOverlap(panels, list);
            Assert.All(panels, panel => AssertWithin(panel, list));
            AssertNoOverlap(tiles, list);
            foreach (var tile in tiles)
            {
                AssertWithin(tile, list);
                Assert.True(tile.Focusable);
                var image = Assert.Single(Descendants(tile).OfType<Image>());
                Assert.Equal(coverPath, Yiye.Behaviors.ShelfCoverLoading.GetPath(image));
            }
            var scroll = Descendants(list).OfType<ScrollViewer>().Single();
            AssertScrollAccess(scroll);
            Assert.InRange(scroll.ScrollableHeight, 0, 1);
            AssertWithin((FrameworkElement)Find(window, "LibraryPager"), root);
            AssertWithin(nextPage, root);
            AssertWithin(previousPage, root);
        }
        void AssertEveryWorkIsReachable()
        {
            window.LibraryView.SetPage(0);
            Layout();
            Assert.False(previousPage.IsEnabled);
            var found = new HashSet<string>();
            var pages = window.LibraryView.PageCount;
            for (var page = 0; page < pages; page++)
            {
                Assert.Equal(page, window.LibraryView.PageIndex);
                AssertCurrentPage();
                foreach (var card in window.LibraryView.PageWorks)
                    Assert.True(found.Add(card.Id), "A work should appear once across library pages.");
                Assert.Equal(page + 1 < pages, nextPage.IsEnabled);
                if (page + 1 < pages)
                {
                    Assert.True(nextPage.Focusable);
                    nextPage.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    Layout();
                }
            }
            Assert.Equal(works.Select(work => work.Id).Order(), found.Order());
            if (pages > 1)
            {
                Assert.True(previousPage.IsEnabled && previousPage.Focusable);
                previousPage.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Layout();
                Assert.Equal(pages - 2, window.LibraryView.PageIndex);
            }
            window.LibraryView.SetPage(0);
            Layout();
        }
        try
        {
            Layout();
            Assert.False(window.LibraryView.IsMonthView);
            Assert.Equal(Visibility.Visible, list.Visibility);
            Assert.Equal(Visibility.Collapsed, monthOverview.Visibility);
            Assert.Equal(1, window.LibraryView.PageCount);
            Assert.Equal(works.Count, list.Items.Count);
            AssertEveryWorkIsReachable();
            SaveSnapshot(root, "library-grid.png");

            width = 980; height = 640;
            Layout();
            void AssertSelectionIndicator(string name, Visibility visibility)
            {
                var button = Assert.IsType<Button>(window.LibraryView.FindName(name));
                var indicator = Assert.IsType<Border>(button.Template.FindName("SelectionIndicator", button));
                Assert.Equal(visibility, indicator.Visibility);
                if (visibility == Visibility.Visible) AssertWithin(indicator, button);
            }
            void Choose(string name)
            {
                Assert.IsType<Button>(window.LibraryView.FindName(name)).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Layout();
            }

            AssertSelectionIndicator("AllFilterButton", Visibility.Visible);
            Choose("ScreenFilterButton");
            AssertSelectionIndicator("AllFilterButton", Visibility.Collapsed);
            AssertSelectionIndicator("ScreenFilterButton", Visibility.Visible);
            Choose("MonthViewButton");
            AssertSelectionIndicator("CoverViewButton", Visibility.Collapsed);
            AssertSelectionIndicator("MonthViewButton", Visibility.Visible);
            AssertSelectionIndicator("ScreenFilterButton", Visibility.Visible);
            Choose("CoverViewButton");
            Choose("AllFilterButton");
            AssertSelectionIndicator("MonthViewButton", Visibility.Collapsed);
            AssertSelectionIndicator("CoverViewButton", Visibility.Visible);
            Assert.True(window.LibraryView.PageCount > 1, "A compact window should use fewer works per page.");
            AssertEveryWorkIsReachable();
            SaveSnapshot(root, "library-grid-compact.png");
            width = 1280; height = 800;
            Layout();

            window.LibraryView.SetMonthView(true);
            Layout();
            Assert.Single(window.LibraryView.LibraryMonths);
            Assert.Single(window.LibraryView.PageMonths);
            Assert.Equal(Visibility.Collapsed, list.Visibility);
            Assert.Equal(Visibility.Visible, monthOverview.Visibility);
            Assert.InRange(monthOverview.ScrollableHeight, 0, 1);
            SaveSnapshot(root, "library-months.png");
            var monthButton = Descendants(monthOverview).OfType<Button>().Single(button => button.Name == "MonthDeckButton");
            AssertWithin(monthButton, monthOverview);
            monthButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Layout();
            Assert.Equal(Visibility.Collapsed, monthOverview.Visibility);
            Assert.Equal(Visibility.Visible, list.Visibility);
            Assert.Equal(works.Count, window.LibraryView.ExpandedMonthWorks.Count);
            AssertEveryWorkIsReachable();

            for (var index = 12; index < 20; index++)
                works.Add(new MediaWork
                {
                    Title = $"收藏作品 {index:00}", Kind = "book", PrimaryCoverPath = coverPath,
                    LatestActivityOn = new DateOnly(2026, 9, 18)
                });
            window.LibraryView.SetWorks(works);
            window.LibraryView.OpenMonth("2026-09");
            Layout();
            Assert.True(window.LibraryView.PageCount > 1);
            Assert.Equal(works.Count, window.LibraryView.ExpandedMonthWorks.Count);
            AssertEveryWorkIsReachable();
            ((Button)Find(window, "MonthBackButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Layout();
            Assert.Equal(Visibility.Visible, monthOverview.Visibility);
            Assert.Equal(Visibility.Collapsed, list.Visibility);
            Assert.Empty(window.LibraryView.ExpandedMonthWorks);
            Assert.Equal(works.Count, Assert.Single(window.LibraryView.LibraryMonths).Works.Count);
            window.LibraryView.SetMonthView(false);
            Layout();
            Assert.Equal(Visibility.Visible, list.Visibility);
            Assert.Equal(0, window.LibraryView.PageIndex);
            AssertEveryWorkIsReachable();

            var datedWorks = Enumerable.Range(0, 18).Select(index => new MediaWork
            {
                Title = $"月份作品 {index}", Kind = "book", PrimaryCoverPath = coverPath,
                LatestActivityOn = new DateOnly(2025, 1, 1).AddMonths(index)
            }).ToArray();
            window.LibraryView.SetWorks(datedWorks);
            window.LibraryView.SetMonthView(true);
            Layout();
            Assert.True(window.LibraryView.PageCount > 1);
            var visitedMonths = new HashSet<string>();
            for (var page = 0; page < window.LibraryView.PageCount; page++)
            {
                Assert.Equal(page, window.LibraryView.PageIndex);
                var decks = Descendants(monthOverview).OfType<Button>().Where(button => button.Name == "MonthDeckButton").ToArray();
                Assert.Equal(window.LibraryView.PageMonths.Count, decks.Length);
                AssertNoOverlap(decks, monthOverview);
                Assert.All(decks, deck => AssertWithin(deck, monthOverview));
                Assert.InRange(monthOverview.ScrollableHeight, 0, 1);
                foreach (var month in window.LibraryView.PageMonths) Assert.True(visitedMonths.Add(month.Key));
                if (page + 1 < window.LibraryView.PageCount)
                {
                    nextPage.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    Layout();
                }
            }
            Assert.Equal(window.LibraryView.LibraryMonths.Select(month => month.Key).Order(), visitedMonths.Order());
            var firstMonth = window.LibraryView.PageMonths[0];
            width = 980;
            height = 640;
            Layout();
            Assert.Contains(firstMonth, window.LibraryView.PageMonths);
            var overviewPage = window.LibraryView.PageIndex;
            var lastMonth = window.LibraryView.PageMonths[^1];
            window.LibraryView.OpenMonth(lastMonth.Key);
            Layout();
            Assert.Equal(lastMonth.Key, window.LibraryView.Selection.ExpandedMonthKey);
            ((Button)Find(window, "MonthBackButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Layout();
            Assert.Equal(overviewPage, window.LibraryView.PageIndex);
            Assert.Contains(window.LibraryView.PageMonths, month => month.Key == lastMonth.Key);
            window.ShowHome();
            Assert.Equal(Visibility.Collapsed, window.LibraryView.Visibility);
            Assert.Equal(Visibility.Visible, ((FrameworkElement)Find(window, "ShellNavigation")).Visibility);
            Assert.True(Selector.GetIsSelected((Button)Find(window, "HomeButton")));
        }
        finally { window.Close(); }
    }

    private static void AssertCompactTagAndMonthLayout()
    {
        var view = new Yiye.Views.LibraryView();
        var tags = Enumerable.Range(1, 72).Select(index => new WorkTag($"tag{index}", $"主题 {index}", "book")).ToArray();
        var book = new MediaWork
        {
            Title = "长标签列表下的作品", Author = "示例作者", Kind = "book",
            LatestActivityOn = new DateOnly(2026, 11, 10), Tags = tags
        };
        view.SetTagCatalog(tags.Select(tag => new TagSummary(tag, 1)).ToArray());
        view.SetWorks([book]);
        view.OpenTagFilter(tags[0]);
        view.SetMonthView(true);
        view.OpenMonth("2026-11");
        var size = new Size(960, 532);
        for (var pass = 0; pass < 2; pass++)
        {
            view.Measure(size);
            view.Arrange(new Rect(size));
            view.UpdateLayout();
        }

        var viewport = (FrameworkElement)view.FindName("PageViewport");
        var list = (ListBox)view.FindName("WorkList");
        var item = Assert.Single(Descendants(list).OfType<ListBoxItem>());
        AssertWithin(item, viewport);
        var tagScroll = Assert.Single(Descendants((FrameworkElement)view.FindName("TagFilterBar")).OfType<ScrollViewer>());
        Assert.True(tagScroll.ScrollableHeight > 0);
        AssertScrollAccess(tagScroll);
        SaveSnapshot(view, "library-compact-many-tags.png");
    }

    private static void AssertMonthFiltering()
    {
        var book = new MediaWork { Title = "September book", Author = "Writer", Kind = "book", LatestActivityOn = new DateOnly(2026, 9, 20) };
        var screen = new MediaWork { Title = "August screen", Kind = "screen", LatestActivityOn = new DateOnly(2026, 8, 20) };
        var undated = new MediaWork { Title = "Unrecorded", Kind = "book" };
        var view = new Yiye.Views.LibraryView();
        var list = (ListBox)view.FindName("WorkList");
        view.SetWorks([book, screen, undated]);
        view.Measure(new Size(1160, 680));
        view.Arrange(new Rect(0, 0, 1160, 680));
        view.UpdateLayout();
        Assert.Equal(3, view.LibraryMonths.Count);
        Assert.False(view.IsMonthView);
        Assert.Equal(3, list.Items.Count);
        Assert.Equal(Visibility.Visible, list.Visibility);
        view.OpenMonth(view.LibraryMonths[0].Key);
        Assert.True(view.IsMonthView);
        Assert.Equal(book.Id, Assert.Single(view.ExpandedMonthWorks).Id);
        view.SetFilter("all", "Writer");
        Assert.Equal(book.Id, Assert.Single(Assert.Single(view.LibraryMonths).Works).Id);
        Assert.Empty(view.ExpandedMonthWorks);
        Assert.Equal(Visibility.Visible, ((ScrollViewer)view.FindName("MonthOverview")).Visibility);
        view.SetFilter("screen", "");
        Assert.Equal(screen.Id, Assert.Single(Assert.Single(view.LibraryMonths).Works).Id);
        view.SetMonthView(false);
        Assert.Equal(screen.Id, Assert.IsType<WorkCard>(Assert.Single(list.Items.Cast<object>())).Id);
        Assert.Equal("影视", Assert.Single(list.Items.Groups!.Cast<CollectionViewGroup>(), group => group.ItemCount > 0).Name);
        string? requested = null;
        view.WorkRequested += id => requested = id;
        list.SelectedItem = view.VisibleWorks[0];
        Assert.Equal(screen.Id, requested);
        Assert.Null(list.SelectedItem);
        view.SetFilter("screen", "missing");
        Assert.Empty(view.LibraryMonths);
        Assert.Empty(view.ExpandedMonthWorks);
        Assert.Equal(Visibility.Visible, ((FrameworkElement)view.FindName("EmptyState")).Visibility);
        Assert.Equal(Visibility.Collapsed, ((FrameworkElement)view.FindName("MonthOverview")).Visibility);
        Assert.Equal(Visibility.Collapsed, list.Visibility);
    }
}
