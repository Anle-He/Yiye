using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using Yiye.Models;
using Yiye.Operations;
using Yiye.Presentation;

namespace Yiye.Tests;

public sealed partial class UiSmokeTests
{
    private static Button[] WorkTiles(DependencyObject shelf) => Descendants(shelf).OfType<Button>()
        .Where(tile => tile.Content is WorkCard && tile.Visibility == Visibility.Visible).ToArray();

    private static void AssertLibraryLayout(TempDatabase context, string coverPath)
    {
        var window = new MainWindow(new LibraryApplication(context.Database));
        window.ShowLibrary();
        var bookTag = new WorkTag("book-tag", "超过按钮宽度的书籍标签", "book");
        var works = Enumerable.Range(0, 19).Select(index => new MediaWork
        {
            Title = index == 11 ? "走夜路请放声歌唱：一段较长的副题" : $"收藏作品 {index:00}",
            Kind = index % 4 == 1 ? "screen" : "book",
            Author = index % 4 == 1 || index == 2 ? null : $"作者 {index:00}",
            Tags = index == 0 ? [bookTag] : [],
            PrimaryCoverPath = index < 3 || index == 11 ? null : coverPath, AggregateRank = index == 1 ? 3.7 : 2.4,
            ExperienceCount = 1, LatestActivityOn = new DateOnly(2026, 9, 18)
        }).ToList();
        window.LibraryView.SetTagCatalog([new TagSummary(bookTag, 1)]);
        window.LibraryView.SetWorks(works);
        var tagToggle = (ToggleButton)Find(window, "TagFilterToggle");
        var tagBar = (Border)Find(window, "TagFilterBar");
        var workCount = (TextBlock)Find(window, "LibraryCountText");
        var list = (Panel)Find(window, "WorkList");
        WorkCard[] DisplayedWorks() => WorkTiles(list).Select(tile => (WorkCard)tile.Content).ToArray();
        var monthOverview = (ScrollViewer)Find(window, "MonthOverview");
        var nextPage = (Button)Find(window, "NextPageButton");
        var previousPage = (Button)Find(window, "PreviousPageButton");
        var root = (Grid)window.Content;
        window.Content = null;
        root.DataContext = window;
        root.Resources = window.Resources;
        double width = 1268, height = 764;
        void Layout()
        {
            for (var pass = 0; pass < 2; pass++)
            {
                root.Measure(new Size(width, height));
                root.Arrange(new Rect(0, 0, width, height));
                root.UpdateLayout();
            }
        }
        void Choose(string name)
        {
            var countLeft = workCount.TranslatePoint(new Point(), root).X;
            Assert.IsType<Button>(window.LibraryView.FindName(name)).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Layout();
            Assert.Equal(countLeft, workCount.TranslatePoint(new Point(), root).X);
            Assert.Equal(Visibility.Visible, tagToggle.Visibility);
            Assert.Equal(window.LibraryView.Selection.Kind != "screen", tagToggle.IsEnabled);
        }
        void AssertSelectionIndicator(string name, Visibility visibility)
        {
            var button = Assert.IsType<Button>(window.LibraryView.FindName(name));
            var indicator = Assert.IsType<Border>(button.Template.FindName("SelectionIndicator", button));
            Assert.Equal(visibility, indicator.Visibility);
            if (visibility == Visibility.Visible) AssertWithin(indicator, button);
        }
        void AssertCurrentPage()
        {
            var tiles = WorkTiles(list);
            Assert.Equal(window.LibraryView.PageWorks.Select(work => work.Id), DisplayedWorks().Select(work => work.Id));
            Assert.Equal(Enumerable.Range(0, tiles.Length), tiles.Select(tile => tile.TabIndex));
            AssertWithin(list, (FrameworkElement)Find(window, "PageViewport"));
            AssertNoOverlap(tiles, list);
            Assert.All(list.Children.OfType<Button>().Except(tiles), tile => Assert.False(tile.IsEnabled));
            foreach (var tile in tiles)
            {
                AssertWithin(tile, list);
                Assert.True(tile.Focusable && tile.IsEnabled);
                var work = Assert.IsType<WorkCard>(tile.DataContext);
                Assert.Equal(work.Title, AutomationProperties.GetName(tile));
                Assert.Equal(work.KindLabel, AutomationProperties.GetItemType(tile));
                var caption = Assert.Single(Descendants(tile).OfType<TextBlock>(), text => text.Name == "ShelfCaption");
                var icon = Assert.Single(Descendants(tile).OfType<Control>(), control => control.Name == "ShelfKindIcon");
                var showKind = window.LibraryView.Selection.Kind == "all" && (work.Kind == "screen" || string.IsNullOrWhiteSpace(work.Author));
                Assert.Equal(showKind ? Visibility.Visible : Visibility.Collapsed, icon.Visibility);
                Assert.Equal(showKind ? work.KindLabel : work.Author ?? "", caption.Text);
                var image = Assert.Single(Descendants(tile).OfType<Image>());
                Assert.Equal(work.PrimaryCoverPath, Yiye.Behaviors.ShelfCoverLoading.GetPath(image));
            }
            Assert.Empty(Descendants(list).OfType<ScrollViewer>());
            AssertWithin((FrameworkElement)Find(window, "LibraryPager"), root);
            AssertWithin(nextPage, root);
            AssertWithin(previousPage, root);
        }
        void AssertEveryWorkIsReachable()
        {
            window.LibraryView.SetPage(0);
            Layout();
            Assert.False(previousPage.IsEnabled);
            var found = new List<string>();
            var pages = window.LibraryView.PageCount;
            for (var page = 0; page < pages; page++)
            {
                Assert.Equal(page, window.LibraryView.PageIndex);
                AssertCurrentPage();
                found.AddRange(window.LibraryView.PageWorks.Select(card => card.Id));
                Assert.Equal(page + 1 < pages, nextPage.IsEnabled);
                if (page + 1 < pages)
                {
                    Assert.True(nextPage.Focusable);
                    nextPage.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    Layout();
                }
            }
            var expected = window.LibraryView.IsMonthView ? window.LibraryView.ExpandedMonthWorks : window.LibraryView.VisibleWorks;
            Assert.Equal(expected.Select(work => work.Id), found);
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
            Assert.Equal(works.Select(work => work.Id), DisplayedWorks().Select(card => card.Id));
            Assert.Equal(Visibility.Hidden, ((FrameworkElement)Find(window, "LibraryPager")).Visibility);
            AssertEveryWorkIsReachable();
            SaveSnapshot(root, "library-grid.png");

            var initialCovers = WorkTiles(list).ToDictionary(tile => ((WorkCard)tile.Content).Id,
                tile => Assert.Single(Descendants(tile).OfType<Image>()));
            Choose("BookFilterButton");
            Assert.Equal(14, WorkTiles(list).Length);
            Assert.All(DisplayedWorks(), card => Assert.Equal("book", card.Kind));
            AssertCurrentPage();
            var countLeft = workCount.TranslatePoint(new Point(), root).X;
            window.LibraryView.OpenTagFilter(bookTag);
            Layout();
            Assert.Equal(Visibility.Visible, tagBar.Visibility);
            Assert.Equal(countLeft, workCount.TranslatePoint(new Point(), root).X);
            Choose("ScreenFilterButton");
            Assert.False(tagToggle.IsChecked);
            Assert.True(ToolTipService.GetShowOnDisabled(tagToggle));
            Assert.Contains("暂无", Assert.IsType<string>(tagToggle.ToolTip));
            Assert.Equal(Visibility.Collapsed, tagBar.Visibility);
            Assert.Equal(5, WorkTiles(list).Length);
            Assert.All(DisplayedWorks(), card => Assert.Equal("screen", card.Kind));
            AssertCurrentPage();
            SaveSnapshot(root, "library-screen-no-tags.png");
            Choose("AllFilterButton");
            Assert.Equal(Visibility.Collapsed, tagBar.Visibility);
            Assert.Empty(window.LibraryView.Selection.SelectedTagIds);
            Choose("RatingSortButton");
            Assert.Equal(works[1].Id, DisplayedWorks()[0].Id);
            AssertEveryWorkIsReachable();
            Assert.All(WorkTiles(list), tile => Assert.Same(initialCovers[((WorkCard)tile.Content).Id],
                Assert.Single(Descendants(tile).OfType<Image>())));
            Choose("RecentSortButton");
            Assert.Equal(works.Select(work => work.Id), DisplayedWorks().Select(card => card.Id));

            // At nine columns the last work moves to page two. Widening by one unit should bring it back.
            width += 10 * ShelfPagination.TileWidth - list.ActualWidth - 1;
            Layout();
            Assert.Equal(18, list.Children.Count);
            Choose("NextPageButton");
            Assert.Equal(works[^1].Id, Assert.Single(window.LibraryView.PageWorks).Id);
            width++;
            Layout();
            Assert.Equal(0, window.LibraryView.PageIndex);
            Assert.Equal(1, window.LibraryView.PageCount);
            Assert.Equal(works.Count, WorkTiles(list).Length);
            AssertCurrentPage();

            width = 980; height = 640;
            Layout();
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
            window.LibraryView.OpenTagFilter(bookTag);
            tagToggle.IsChecked = false;
            tagToggle.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            Layout();
            Assert.Equal(bookTag.Name, ((TextBlock)Find(window, "TagFilterLabel")).Text);
            Assert.Contains(bookTag.Name, Assert.IsType<string>(tagToggle.ToolTip));
            Choose("ScreenFilterButton");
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
            var monthButton = Descendants(monthOverview).OfType<Button>().Single(button => button.Content is LibraryMonth);
            AssertWithin(monthButton, monthOverview);
            var slots = Descendants(monthButton).OfType<Image>().Where(image => image.Name == "MonthCover").ToArray();
            Assert.Equal(3, slots.Length);
            foreach (var filter in new[] { "BookFilterButton", "ScreenFilterButton", "AllFilterButton" })
            {
                Choose(filter);
                var month = Assert.Single(window.LibraryView.PageMonths);
                Assert.Same(month, monthButton.Content);
                Assert.Equal(month.Works.Take(3).Reverse().Select(card => card.Id),
                    slots.Select(image => Assert.IsType<LibraryMonthPreview>(image.DataContext).Work.Id));
            }
            monthButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Layout();
            Assert.Equal(Visibility.Collapsed, monthOverview.Visibility);
            Assert.Equal(Visibility.Visible, list.Visibility);
            Assert.Equal(works.Count, window.LibraryView.ExpandedMonthWorks.Count);
            AssertEveryWorkIsReachable();

            for (var index = works.Count; index < 23; index++)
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
                var decks = Descendants(monthOverview).OfType<Button>()
                    .Where(button => button.Content is LibraryMonth && button.Visibility == Visibility.Visible).ToArray();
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
            window.ShowHomeAsync().GetAwaiter().GetResult();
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
        for (var index = 1; index <= 18; index++)
            tags[index] = tags[index] with { Name = $"主题 1/分支 {index}", ParentId = tags[0].Id };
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
        var list = (Panel)view.FindName("WorkList");
        var item = Assert.Single(WorkTiles(list));
        AssertWithin(item, viewport);
        var tagScroll = Assert.Single(Descendants((FrameworkElement)view.FindName("TagFilterBar")).OfType<ScrollViewer>());
        Assert.True(tagScroll.ScrollableHeight > 0);
        var choices = Descendants((FrameworkElement)view.FindName("BookTagChoices")).OfType<ToggleButton>().ToArray();
        Assert.Equal(tags.Length, choices.Length);
        AssertNoOverlap(choices, tagScroll);
        foreach (var choice in choices) AssertWithin(choice, tagScroll, vertical: false);
        AssertScrollAccess(tagScroll);
        SaveSnapshot(view, "library-compact-many-tags.png");
    }

    private static void AssertMonthFiltering()
    {
        var book = new MediaWork { Title = "September book", Author = "Writer", Kind = "book", LatestActivityOn = new DateOnly(2026, 9, 20) };
        var screen = new MediaWork { Title = "August screen", Kind = "screen", LatestActivityOn = new DateOnly(2026, 8, 20) };
        var undated = new MediaWork { Title = "Unrecorded", Kind = "book" };
        var view = new Yiye.Views.LibraryView();
        var list = (Panel)view.FindName("WorkList");
        view.SetWorks([book, screen, undated]);
        view.Measure(new Size(1160, 680));
        view.Arrange(new Rect(0, 0, 1160, 680));
        view.UpdateLayout();
        Assert.Equal(3, view.LibraryMonths.Count);
        Assert.False(view.IsMonthView);
        Assert.Equal(3, WorkTiles(list).Length);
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
        var screenTile = Assert.Single(WorkTiles(list));
        Assert.Equal(screen.Id, Assert.IsType<WorkCard>(screenTile.Content).Id);
        Assert.Equal("screen", Assert.Single(view.PageWorks).Kind);
        string? requested = null;
        view.WorkRequested += id => requested = id;
        screenTile.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Assert.Equal(screen.Id, requested);
        view.SetFilter("screen", "missing");
        Assert.Empty(view.LibraryMonths);
        Assert.Empty(view.ExpandedMonthWorks);
        Assert.Equal(Visibility.Visible, ((FrameworkElement)view.FindName("EmptyState")).Visibility);
        Assert.Equal(Visibility.Collapsed, ((FrameworkElement)view.FindName("MonthOverview")).Visibility);
        Assert.Equal(Visibility.Collapsed, list.Visibility);
        Assert.Empty(WorkTiles(list));
    }
}
