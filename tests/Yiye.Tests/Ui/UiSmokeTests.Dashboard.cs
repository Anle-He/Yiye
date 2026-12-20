using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using Yiye.Behaviors;
using Yiye.Models;
using Yiye.Presentation;

namespace Yiye.Tests;

public sealed partial class UiSmokeTests
{
    private static void AssertDashboardLayout(MainWindow window, string coverPath)
    {
        var samples = Enumerable.Range(1, 6).Select(index => new DashboardShowcaseItem
        {
            WorkId = index.ToString(),
            Title = index is 3 or 6 ? "一部标题很长的作品，封面与标题仍应可以辨认和打开" : $"收藏作品 {index}",
            Kind = index <= 3 ? "book" : "screen",
            Author = "示例作者",
            PrimaryCoverPath = coverPath,
            AggregateRank = index is 1 or 4 ? 3.3 : 3.5,
            RatingCount = 2,
            CompletionCount = 2,
            FirstCompletedOn = new DateOnly(2026, 1, index),
            LatestCompletedOn = new DateOnly(2026, 8, index)
        }).ToArray();
        void Populate(Yiye.Views.DashboardView target)
        {
            var works = samples.Select(item => new MediaWork
            {
                Id = item.WorkId, Title = item.Title, Kind = item.Kind,
                ExperienceCount = item.CompletionCount, RatedExperienceCount = item.RatingCount
            }).Append(new MediaWork { Id = "unread", Title = "尚未读完的书", Kind = "book" }).ToArray();
            target.Render(works, new DashboardShowcase
            {
                CompletedWorks = samples,
                TopAuthors = Enumerable.Range(1, 8).Select(index => new DashboardAuthorRank
                {
                    Position = index,
                    Author = new[] { "示例作者", "加西亚·马尔克斯", "Jane Austen", "村上春树", "林晓光", "波伏瓦", "鲁迅", "毛姆" }[index - 1],
                    WorkCount = index == 1 ? 3 : 2, RatingCount = 3, Score = index == 3 ? 4.2 : 4.8 - index * 0.3
                }).ToArray()
            });
            Assert.Equal("3", ((TextBlock)target.FindName("DashboardBookCountText")).Text);
            Assert.Equal("3", ((TextBlock)target.FindName("DashboardScreenCountText")).Text);
            var statistics = (FrameworkElement)target.FindName("DashboardCollectionHeader");
            Assert.Equal(Visibility.Visible, statistics.Visibility);
            Assert.Equal(4, ((StackPanel)statistics).Children.OfType<TextBlock>().Count());
            Assert.Null(target.FindName("DashboardBookRule"));
            Assert.Null(target.FindName("DashboardScreenRule"));
            Assert.Equal($"书籍 {0.5:P0}  影视 {0.5:P0}", statistics.ToolTip);
        }

        // The isolated view verifies requests without routing synthetic IDs to a database.
        var view = new Yiye.Views.DashboardView();
        view.Render([new MediaWork { Id = "unread", Title = "尚未读完的书", Kind = "book" }],
            new DashboardShowcase { CompletedWorks = [], TopAuthors = [] });
        Assert.Equal(Visibility.Collapsed, ((FrameworkElement)view.FindName("DashboardCollectionHeader")).Visibility);
        Assert.Equal(Visibility.Collapsed, ((FrameworkElement)view.FindName("DashboardColumns")).Visibility);
        Assert.Equal(Visibility.Visible, ((FrameworkElement)view.FindName("DashboardRecentEmptyState")).Visibility);
        Populate(view);
        var requestedWorks = new List<string>();
        view.WorkRequested += requestedWorks.Add;
        var panel = (FrameworkElement)view.FindName("DashboardShowcasePanel");
        foreach (var width in new[] { 1100d, 850d, 600d })
        {
            for (var pass = 0; pass < 2; pass++)
            {
                panel.Measure(new Size(width, double.PositiveInfinity));
                panel.Arrange(new Rect(0, 0, width, panel.DesiredSize.Height));
                panel.UpdateLayout();
            }
            var recent = (ItemsControl)view.FindName("RecentWorkPicker");
            Assert.Equal(samples.Length, recent.Items.Count);
            var recentButtons = Descendants(recent).OfType<Button>().Where(button => button.Tag is ShowcaseCard).ToArray();
            Assert.Equal(samples.OrderByDescending(item => item.LatestCompletedOn).Select(item => item.WorkId), recentButtons.Select(button => ((ShowcaseCard)button.Tag).WorkId));
            AssertNoOverlap(recentButtons, recent);
            foreach (var button in recentButtons)
            {
                AssertWithin(button, recent);
                var work = Assert.IsType<ShowcaseCard>(button.Tag);
                Assert.Equal(work.Title, button.ToolTip);
                Assert.Equal(work.Title, System.Windows.Automation.AutomationProperties.GetName(button));
                var title = Assert.Single(Descendants(button).OfType<TextBlock>(), text => text.Name == "RecentTitle");
                Assert.Equal(work.Title, title.Text);
                AssertWithin(title, button);
                var date = Assert.Single(Descendants(button).OfType<TextBlock>(), text => text.Name == "RecentCompletionDate");
                var completedOn = samples.Single(sample => sample.WorkId == work.WorkId).LatestCompletedOn;
                Assert.Equal($"{completedOn.Month}月{completedOn.Day}日", date.Text);
                AssertNoOverlap([title, date], button);
                AssertWithin(date, button);
                var image = Assert.Single(Descendants(button).OfType<Image>(), image => image.Name == "RecentCoverImage");
                Assert.Equal(coverPath, ShelfCoverLoading.GetPath(image));
                Assert.Null(image.Source);
                Assert.True(ShelfCoverLoading.GetIsPending(image));
            }
            var recentCovers = recentButtons.Select(button =>
                Assert.Single(Descendants(button).OfType<Viewbox>(), cover => cover.Name == "RecentCoverSize")
            ).Select(cover => cover.TransformToAncestor(recent).TransformBounds(new Rect(cover.RenderSize))).ToArray();
            Assert.All(recentCovers.Skip(1), cover => Assert.True(recentCovers[0].Height > cover.Height));
            FrameworkElement TimelinePart(Button button, string name) =>
                Assert.Single(Descendants(button).OfType<FrameworkElement>(), element => element.Name == name);
            Rect RecentBounds(FrameworkElement element) =>
                element.TransformToAncestor(recent).TransformBounds(new Rect(element.RenderSize));
            var dots = recentButtons.Select(button => RecentBounds(TimelinePart(button, "RecentTimelineDot"))).ToArray();
            for (var index = 0; index < dots.Length; index++)
            {
                Assert.InRange(Math.Abs(dots[index].Left + dots[index].Width / 2 -
                                        (recentCovers[index].Left + recentCovers[index].Width / 2)), 0, 1);
                Assert.InRange(Math.Abs(dots[index].Top + dots[index].Height / 2 -
                                        (dots[0].Top + dots[0].Height / 2)), 0, 1);
                var before = TimelinePart(recentButtons[index], "RecentTimelineBefore");
                var after = TimelinePart(recentButtons[index], "RecentTimelineAfter");
                Assert.Equal(index == 0 ? Visibility.Hidden : Visibility.Visible, before.Visibility);
                Assert.Equal(index == dots.Length - 1 ? Visibility.Hidden : Visibility.Visible, after.Visibility);
                if (index + 1 < dots.Length)
                {
                    var nextBefore = TimelinePart(recentButtons[index + 1], "RecentTimelineBefore");
                    Assert.InRange(Math.Abs(RecentBounds(after).Right - RecentBounds(nextBefore).Left), 0, 1);
                }
            }
            var rightmostCover = recentCovers.MaxBy(cover => cover.Right);
            var rightMargin = recent.ActualWidth - rightmostCover.Right;
            Assert.True(rightMargin <= recentCovers[0].Left + rightmostCover.Width);
            Assert.All(recentCovers.Skip(1), cover => Assert.InRange(cover.Bottom - recentCovers[0].Bottom, -1, 1));
            var groups = new[] { "DashboardBookRanking", "DashboardScreenRanking", "DashboardAuthorRanking" }
                .Select(name => (FrameworkElement)view.FindName(name)).ToArray();
            AssertDashboardRankingLayout(panel, groups, sideBySide: width >= 780);
            if (width >= 780)
            {
                Rect DashboardBounds(string name)
                {
                    var element = (FrameworkElement)view.FindName(name);
                    return element.TransformToAncestor(panel).TransformBounds(new Rect(element.RenderSize));
                }
                var headingBounds = DashboardBounds("BookHeading");
                var bookBounds = DashboardBounds("BookRanks");
                foreach (var (otherHeading, otherContent) in new[] { ("ScreenHeading", "ScreenRanks"), ("AuthorHeadingPanel", "AuthorRankContent") })
                {
                    Assert.InRange(Math.Abs(DashboardBounds(otherHeading).Top - headingBounds.Top), 0, 1);
                    var contentBounds = DashboardBounds(otherContent);
                    Assert.InRange(Math.Abs(contentBounds.Top - bookBounds.Top), 0, 1);
                    Assert.InRange(Math.Abs(contentBounds.Bottom - bookBounds.Bottom), 0, 1);
                }
            }
            foreach (var name in new[] { "DashboardBookRanking", "DashboardScreenRanking" })
            {
                var ranking = (FrameworkElement)view.FindName(name);
                var buttons = Descendants(ranking).OfType<Button>().Where(button => button.Tag is ShowcaseCard).ToArray();
                Assert.Equal(3, buttons.Length);
                AssertNoOverlap(buttons, ranking);
                Assert.All(buttons, button => AssertWithin(button, ranking));
            }
            AssertDashboardRankingVisuals(view, checkTextBounds: width >= 850);
            Assert.Empty(Descendants(panel).OfType<Expander>());
            var shelf = (FrameworkElement)view.FindName("DashboardShelf");
            var statistics = (FrameworkElement)view.FindName("DashboardCollectionHeader");
            var heading = (FrameworkElement)view.FindName("RecentHeading");
            AssertWithin(shelf, panel);
            AssertWithin(statistics, shelf);
            AssertNoOverlap([heading, statistics, recent], shelf);
            foreach (var button in Descendants(panel).OfType<Button>().Where(button => button.ActualHeight > 0 && button.Tag is ShowcaseCard))
            {
                Assert.True(button.IsEnabled && button.Focusable);
                requestedWorks.Clear();
                button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Assert.Equal(((ShowcaseCard)button.Tag).WorkId, Assert.Single(requestedWorks));
            }
            SaveSnapshot(panel, $"dashboard-showcase-{width:0}.png");
        }

        // A tie at the cutoff must stay together, even when it pushes the list beyond three works.
        var many = new[] { 3.5, 3.5, 3.3, 3.1, 3.1, 3.1, 3.1, 2.9 }.Select((score, i) =>
            new DashboardShowcaseItem { WorkId = $"tie-{i}", Title = $"并列作品 {i}", CompletionCount = 1, AggregateRank = score }).ToArray();
        view.Render(many.Select(item => new MediaWork { Id = item.WorkId, Title = item.Title, Kind = item.Kind }).ToArray(),
            new DashboardShowcase { CompletedWorks = many });
        panel.Measure(new Size(850, double.PositiveInfinity));
        panel.Arrange(new Rect(0, 0, 850, panel.DesiredSize.Height));
        panel.UpdateLayout();
        var ranks = (ItemsControl)view.FindName("BookRanks");
        var groupsWithTies = Descendants(ranks).OfType<Border>().Where(border => border.Name == "RankGroup").ToArray();
        Assert.Equal([2, 1, 4], groupsWithTies.Select(group => Descendants(group).OfType<Button>().Count()));
        Assert.Equal(["壹", "贰", "叁"], Descendants(ranks).OfType<TextBlock>().Where(text => text.Name == "RankPosition").Select(text => text.Text));
        Assert.Null(ranks.Tag);
        Assert.All(Descendants(ranks).OfType<Border>().Where(border => border.Name == "RankLeader"),
            leader => Assert.Equal(Visibility.Collapsed, leader.Visibility));
        AssertNoOverlap(groupsWithTies, ranks);
        var tiedButtons = Descendants(ranks).OfType<Button>().ToArray();
        AssertNoOverlap(tiedButtons, ranks);
        requestedWorks.Clear();
        foreach (var button in tiedButtons)
        {
            AssertWithin(button, ranks);
            button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        }
        Assert.Equal(many.Take(7).Select(item => item.WorkId), requestedWorks);

        AssertDashboardIndex();
        AssertAuthorShelfLayouts(view, samples);

        var missingCover = new DashboardShowcaseItem
        {
            WorkId = "missing-cover", Title = "没有封面的书", Kind = "book",
            CompletionCount = 1, RatingCount = 1, AggregateRank = 2.4,
            Author = "缺图作者",
            LatestCompletedOn = new DateOnly(2026, 10, 1)
        };
        view.Render([new MediaWork { Id = missingCover.WorkId, Title = missingCover.Title, Kind = "book" }],
            new DashboardShowcase
            {
                CompletedWorks = [missingCover],
                TopAuthors = [new DashboardAuthorRank { Position = 1, Author = "缺图作者", WorkCount = 1, RatingCount = 1, Score = 3.1 }]
            });
        panel.Measure(new Size(850, double.PositiveInfinity));
        panel.Arrange(new Rect(0, 0, 850, panel.DesiredSize.Height));
        panel.UpdateLayout();
        Assert.Null(Assert.Single(Descendants(panel).OfType<Image>(), image => image.Name == "RecentCoverImage").Source);
        var placeholder = Assert.Single(Descendants(panel).OfType<Border>(), border => border.Name == "RecentPlaceholder");
        Assert.Equal(Visibility.Visible, placeholder.Visibility);
        var placeholderTitle = Assert.Single(Descendants(placeholder).OfType<TextBlock>(), text => text.Name == "RecentPlaceholderTitle");
        Assert.Equal(missingCover.Title, placeholderTitle.Text.Replace("\u2060", string.Empty));
        Assert.Equal(missingCover.Title, AutomationProperties.GetName(placeholderTitle));
        var titleRun = Assert.IsType<Run>(placeholderTitle.Inlines.FirstInline);
        var penultimate = titleRun.ContentStart.GetPositionAtOffset(titleRun.Text.Length - 3)!
            .GetCharacterRect(LogicalDirection.Forward);
        var last = titleRun.ContentStart.GetPositionAtOffset(titleRun.Text.Length - 1)!
            .GetCharacterRect(LogicalDirection.Forward);
        Assert.False(penultimate.IsEmpty || last.IsEmpty);
        Assert.Equal(penultimate.Top, last.Top, precision: 2);
        AssertWithin(placeholderTitle, placeholder);
        var track = Descendants(panel).OfType<Border>().Where(border => border.Name is "RecentTimelineBefore" or "RecentTimelineAfter").ToArray();
        Assert.Equal(2, track.Length);
        Assert.All(track, segment => Assert.Equal(Visibility.Hidden, segment.Visibility));
        Assert.Equal(Visibility.Collapsed, ((FrameworkElement)view.FindName("DashboardScreenRanking")).Visibility);
        var bookRanks = (ItemsControl)view.FindName("BookRanks");
        Assert.Empty(Descendants(bookRanks).OfType<Image>());
        var missingCoverAction = Assert.Single(Descendants(bookRanks).OfType<Button>(), button => button.Name == "RankAction");
        requestedWorks.Clear();
        missingCoverAction.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Assert.Equal(missingCover.WorkId, Assert.Single(requestedWorks));
        SaveSnapshot(panel, "dashboard-missing-cover.png");
        Assert.Single(AssertAuthorShelfVisuals(view));

        Populate(window.HomeView);
        ((FrameworkElement)Find(window, "DashboardHero")).Visibility = Visibility.Collapsed;
        ((FrameworkElement)Find(window, "DashboardCollectionHeader")).Visibility = Visibility.Visible;
        var scroll = (ScrollViewer)Find(window, "DashboardScroll");
        var root = (Grid)window.Content;
        window.Content = null;
        root.DataContext = window;
        root.Resources = window.Resources;
        foreach (var height in new[] { 800d, 768d, 640d, 800d })
        {
            scroll.Visibility = Visibility.Visible;
            root.Measure(new Size(1280, height));
            root.Arrange(new Rect(0, 0, 1280, height));
            root.UpdateLayout();
            AssertScrollAccess(scroll);
            if (height >= 768)
                Assert.InRange(scroll.ScrollableHeight, 0, 1);
            AssertWithin((Button)Find(window, "GlobalAddWorkButton"), root);
            AssertWithin((TextBox)Find(window, "GlobalSearchBox"), root);
        }
        foreach (var width in new[] { 1092d, 1096d, 1100d, 1096d, 1280d })
        {
            root.Measure(new Size(width, 800));
            root.Arrange(new Rect(0, 0, width, 800));
            root.UpdateLayout();
            var density = window.HomeView.Tag;
            for (var pass = 0; pass < 3; pass++)
            {
                root.InvalidateMeasure();
                root.Measure(new Size(width, 800));
                root.Arrange(new Rect(0, 0, width, 800));
                root.UpdateLayout();
                Assert.Equal(density, window.HomeView.Tag);
            }
            Assert.InRange(scroll.ScrollableHeight, 0, 1);
        }
        SaveSnapshot(root, "dashboard-full.png");
        var divider = (Border)Find(window, "ShellToolbarDivider");
        var navigation = (StackPanel)Find(window, "ShellNavigation");
        var homeNavigationBounds = navigation.TransformToAncestor(root).TransformBounds(new Rect(navigation.RenderSize));
        Assert.Equal(Visibility.Visible, divider.Visibility);
        window.ShowLibrary();
        root.Measure(new Size(1280, 800));
        root.Arrange(new Rect(0, 0, 1280, 800));
        root.UpdateLayout();
        Assert.Equal(Visibility.Visible, divider.Visibility);
        Assert.Equal(homeNavigationBounds, navigation.TransformToAncestor(root).TransformBounds(new Rect(navigation.RenderSize)));
        var libraryButton = (Button)Find(window, "LibraryButton");
        Assert.True(Selector.GetIsSelected(libraryButton));
        var add = (Button)Find(window, "GlobalAddWorkButton");
        Assert.True(add.IsEnabled && add.Focusable);
        AssertWithin(add, root);
        AssertWithin((TextBox)Find(window, "GlobalSearchBox"), root);

        // A shown host includes the title bar, matching the real minimum window's viewport.
        window.ShowHomeAsync().GetAwaiter().GetResult();
        var compactHost = new Window
        {
            Content = root, Width = 980, Height = 640, WindowStyle = window.WindowStyle,
            Style = window.Style, FontFamily = window.FontFamily, FontSize = window.FontSize,
            Foreground = window.Foreground, Background = window.Background,
            UseLayoutRounding = window.UseLayoutRounding, ShowActivated = false, ShowInTaskbar = false
        };
        TextOptions.SetTextFormattingMode(compactHost, TextOptions.GetTextFormattingMode(window));
        InputMethod.SetIsInputMethodEnabled(compactHost, false);
        try
        {
            compactHost.Show();
            compactHost.UpdateLayout();
            var covers = Descendants(window.HomeView).OfType<Image>()
                .Where(image => image.Name is "RecentCoverImage" or "RankCoverImage").ToArray();
            Assert.Equal(9, covers.Length); // Six on the timeline, three posters in the film index.
            Assert.All(covers, image => Assert.Null(image.Source));
            var layout = Descendants(window.HomeView).OfType<FrameworkElement>()
                .Where(element => element.Name is "RecentCoverSize" or "RecentTitle" or "RecentCompletionDate"
                    or "RecentTimelineDot" or "RankThumbnail" or "RankTitle" or "RankScore" or "DashboardColumns")
                .ToArray();
            Rect Bounds(FrameworkElement element) =>
                element.TransformToAncestor(root).TransformBounds(new Rect(element.RenderSize));
            var firstLayout = layout.Select(Bounds).ToArray();
            WaitForCoverRequests(covers);
            compactHost.UpdateLayout();
            Assert.All(covers, image => Assert.NotNull(image.Source));
            Assert.Equal(firstLayout, layout.Select(Bounds));
            Assert.InRange(scroll.ScrollableHeight, 0, 1);
            foreach (var name in new[] { "DashboardRecentSection", "DashboardCollectionHeader" })
                AssertWithin((FrameworkElement)Find(window, name), scroll);
            AssertWithin(add, root);
            AssertWithin((TextBox)Find(window, "GlobalSearchBox"), root);
            SaveSnapshot(compactHost, "dashboard-full-compact.png");
            AssertDashboardRankingVisuals(window.HomeView, checkTextBounds: true, coversLoaded: true);

            var recentButton = Descendants(window.HomeView).OfType<Button>().First(button => button.Name == "RecentAction");
            var recentCover = Assert.Single(Descendants(recentButton).OfType<Image>(), image => image.Name == "RecentCoverImage");
            recentCover.SetCurrentValue(ShelfCoverLoading.PathProperty, coverPath + ".missing");
            Assert.True(ShelfCoverLoading.GetIsPending(recentCover));
            WaitForCoverRequests([recentCover]);
            Assert.Null(recentCover.Source);
            var missing = Assert.Single(Descendants(recentButton).OfType<Border>(), border => border.Name == "RecentPlaceholder");
            Assert.Equal(Visibility.Visible, missing.Visibility);
            var poster = covers.First(image => image.Name == "RankCoverImage");
            poster.SetCurrentValue(ShelfCoverLoading.PathProperty, coverPath + ".missing");
            WaitForCoverRequests([poster]);
            var posterSlot = Assert.IsType<Grid>(poster.Parent);
            Assert.Null(poster.Source);
            Assert.Equal(Visibility.Visible, Assert.Single(posterSlot.Children.OfType<Border>(), b => b.Name == "RankPlaceholder").Visibility);
            AssertAuthorShelfKeyboard(window.HomeView, compactHost, add);
        }
        finally { compactHost.Close(); }
    }

    private static void AssertDashboardIndex()
    {
        var view = new Yiye.Views.DashboardView { UseLayoutRounding = true };
        // Two, four and one book share the first three scores. The facing page has only one film in second place.
        var entries = new[] { 3.5, 3.5, 3.3, 3.3, 3.3, 3.3, 3.1, 3.5, 3.5, 3.3, 3.1 }.Select((score, i) =>
            new DashboardShowcaseItem
            {
                WorkId = $"index-{i}", Kind = i < 7 ? "book" : "screen", Title = i switch
                {
                    2 => "旧码头、灯塔与夜航的人", 4 => "穿过山谷去海边的旅人", _ => $"作品 {i}"
                },
                Author = i == 4 ? "安东尼·罗德里格" : "示例作者",
                CompletionCount = 1, LatestCompletedOn = new DateOnly(2026, 12, 19 - i), AggregateRank = score
            }).ToArray();
        view.Render(entries.Select(item => new MediaWork { Id = item.WorkId, Title = item.Title, Kind = item.Kind }).ToArray(),
            new DashboardShowcase
            {
                CompletedWorks = entries,
                TopAuthors = [new DashboardAuthorRank { Position = 1, Author = "示例作者", Score = 4.5, WorkCount = 2 }]
            });
        var scroll = (ScrollViewer)view.FindName("DashboardScroll");
        var books = (ItemsControl)view.FindName("BookRanks");
        var films = (ItemsControl)view.FindName("ScreenRanks");
        var shelf = (ItemsControl)view.FindName("AuthorShelf");
        void Layout(int width, int height)
        {
            view.Measure(new Size(width, height));
            view.Arrange(new Rect(0, 0, width, height));
            view.UpdateLayout();
        }
        // Actual page area below the frame and toolbar, including a resize back to the original window.
        foreach (var (width, height) in new[] { (1267, 700), (967, 540), (1087, 620), (1267, 668), (1267, 700) })
        {
            Layout(width, height);
            Assert.Equal(Visibility.Collapsed, scroll.ComputedVerticalScrollBarVisibility);
            Assert.Equal(0, scroll.ScrollableHeight);
            AssertWithin(books, scroll);
            AssertWithin(films, scroll);
            AssertWithin(shelf, scroll);
            var spine = Assert.Single(AssertAuthorShelfVisuals(view));
            var gap = spine.TranslatePoint(new Point(), shelf).Y;
            Assert.InRange(gap, 12, 32);
            Assert.InRange(shelf.ActualHeight - gap - spine.ActualHeight, -1, 1);
            SaveSnapshot(view, $"dashboard-index-{width}-{height}.png");
            var second = Descendants(books).OfType<Border>().Where(b => b.Name == "RankGroup").ElementAt(1);
            var opposite = Descendants(films).OfType<Border>().Where(b => b.Name == "RankGroup").ElementAt(1);
            Assert.True(second.ActualHeight > opposite.ActualHeight);
            var score = Assert.Single(Descendants(second).OfType<TextBlock>(), t => t.Name == "RankScore");
            Assert.Equal("3.3", score.Text);
            Assert.Equal("贰", Assert.Single(Descendants(second).OfType<TextBlock>(), t => t.Name == "RankPosition").Text);
            var buttons = Descendants(second).OfType<Button>().ToArray();
            Assert.Equal(entries[2..6].Select(e => e.WorkId), buttons.Select(b => ((ShowcaseCard)b.Tag).WorkId));
            AssertNoOverlap(buttons, second);
            Assert.InRange(Math.Abs(score.TranslatePoint(new Point(0, score.ActualHeight / 2), second).Y - second.ActualHeight / 2), 0, 1);
            foreach (var button in buttons)
            {
                AssertWithin(button, second);
                Assert.Equal("并列第 2 名，3.3 分", AutomationProperties.GetHelpText(button));
                var title = Assert.Single(Descendants(button).OfType<TextBlock>(), t => t.Name == "RankTitle");
                Assert.Equal(TextWrapping.NoWrap, title.TextWrapping);
                AssertWithin(Assert.Single(Descendants(button).OfType<Border>(), b => b.Name == "RankLeader"), button);
            }
        }
        var longList = Enumerable.Range(1, 30).Select(i => new DashboardShowcaseItem
        {
            WorkId = $"long-{i}", Kind = "book", Title = $"作品 {i}", CompletionCount = 1, AggregateRank = 3.3
        }).ToArray();
        view.Render(longList.Select(item => new MediaWork { Id = item.WorkId, Title = item.Title, Kind = item.Kind }).ToArray(),
            new DashboardShowcase { CompletedWorks = longList });
        Layout(967, 540);
        Assert.Equal(Visibility.Visible, scroll.ComputedVerticalScrollBarVisibility);
        Assert.True(scroll.ScrollableHeight > 0);
        AssertScrollAccess(scroll);
        scroll.ScrollToBottom();
        view.UpdateLayout();
        AssertWithin(Descendants(books).OfType<Button>().Last(), scroll);
    }

    private static void AssertDashboardRankingVisuals(Yiye.Views.DashboardView view, bool checkTextBounds, bool coversLoaded = false)
    {
        static T Named<T>(DependencyObject root, string name) where T : FrameworkElement =>
            Assert.Single(Descendants(root).OfType<T>(), element => element.Name == name);

        static Rect Bounds(FrameworkElement element, FrameworkElement container) =>
            element.TransformToAncestor(container).TransformBounds(new Rect(element.RenderSize));

        foreach (var (section, expectedIds) in new[]
        {
            ("DashboardBookRanking", new[] { "3", "2", "1" }),
            ("DashboardScreenRanking", new[] { "6", "5", "4" })
        })
        {
            var ranking = (FrameworkElement)view.FindName(section);
            var buttons = Descendants(ranking).OfType<Button>().Where(button => button.Tag is ShowcaseCard).ToArray();
            Assert.Equal(expectedIds, buttons.Select(button => ((ShowcaseCard)button.Tag).WorkId));
            var rows = Descendants(ranking).OfType<Border>().Where(border => border.Name == "RankGroup").ToArray();
            Assert.Equal(2, rows.Length);
            AssertNoOverlap(rows, ranking);
            var firstScore = Bounds(Named<TextBlock>(rows[0], "RankScore"), ranking);
            for (var index = 0; index < rows.Length; index++)
            {
                var row = rows[index];
                var position = Named<TextBlock>(row, "RankPosition");
                var score = Named<TextBlock>(row, "RankScore");
                var works = Named<ItemsControl>(row, "RankWorks");
                Assert.Equal(index == 0 ? "壹" : "贰", position.Text);
                Assert.Equal(index == 0 ? "3.5" : "3.3", score.Text);
                Assert.DoesNotContain(Descendants(row).OfType<TextBlock>(), text => text.Text == "并列");
                Assert.Equal(index == 0 ? 2 : 1, works.Items.Count);
                AssertWithin(position, row);
                AssertWithin(works, row);
                AssertWithin(score, row);
                AssertNoOverlap([position, works, score], row);
                Assert.True(Bounds(score, row).Right < Bounds(works, row).Left);
                Assert.InRange(Math.Abs(Bounds(score, ranking).Right - firstScore.Right), 0, 1);
                Assert.All(Descendants(works).OfType<Button>(), button =>
                    Assert.Equal(index == 0 ? "并列第 1 名，3.5 分" : "第 2 名，3.3 分", AutomationProperties.GetHelpText(button)));
            }
            var firstTitle = Bounds(Named<TextBlock>(buttons[0], "RankTitle"), ranking);
            for (var i = 0; i < buttons.Length; i++)
            {
                var button = buttons[i];
                var card = Assert.IsType<ShowcaseCard>(button.Tag);
                var title = Named<TextBlock>(button, "RankTitle");
                var credit = Named<TextBlock>(button, "RankCredit");
                Assert.Equal(card.Title, title.Text);
                Assert.Equal(card.RankToolTip, button.ToolTip);
                Assert.Equal(card.Kind == "book" ? card.Author : card.CompletionDateLabel, credit.Text);
                Assert.Equal(TextWrapping.NoWrap, title.TextWrapping);
                if (i > 0) Assert.True(Bounds(button, ranking).Top >= Bounds(buttons[i - 1], ranking).Bottom);
                if (checkTextBounds)
                {
                    AssertWithin(title, button);
                    AssertWithin(credit, button);
                    AssertNoOverlap([title, credit], button);
                    Assert.InRange(Math.Abs(Bounds(title, ranking).Left - firstTitle.Left), 0, 1);
                }
                if (card.Kind == "book")
                {
                    Assert.Empty(Descendants(button).OfType<Image>());
                    continue;
                }
                var image = Named<Image>(button, "RankCoverImage");
                Assert.Equal(coversLoaded, image.Source is not null);
                Assert.Equal(!coversLoaded, ShelfCoverLoading.GetIsPending(image));
                AssertWithin(Named<Grid>(button, "RankThumbnail"), button);
                if (coversLoaded) AssertWithin(image, button);
                Assert.Equal(Visibility.Collapsed, Named<Border>(button, "RankPlaceholder").Visibility);
                Assert.Equal(coversLoaded ? Visibility.Collapsed : Visibility.Visible, Named<Border>(button, "RankPendingCover").Visibility);
                if (checkTextBounds) AssertNoOverlap([Named<Grid>(button, "RankThumbnail"), title, credit], button);
            }
        }

        AssertAuthorShelfVisuals(view);
    }

    private static void AssertDashboardRankingLayout(FrameworkElement panel, FrameworkElement[] groups, bool sideBySide)
    {
        Assert.All(groups, group => Assert.True(group.ActualWidth > 0 && group.ActualHeight > 0));
        AssertNoOverlap(groups, panel);
        var bounds = groups.Select(group => group.TransformToAncestor(panel).TransformBounds(new Rect(group.RenderSize))).ToArray();
        Assert.InRange(Math.Abs(bounds[0].Left), 0, 1);
        Assert.InRange(Math.Abs(panel.ActualWidth - bounds[^1].Right), 0, 1);
        for (var index = 1; index < bounds.Length; index++)
        {
            if (sideBySide)
            {
                Assert.InRange(Math.Abs(bounds[index].Top - bounds[0].Top), 0, 1);
                var gap = bounds[index].Left - bounds[index - 1].Right;
                Assert.InRange(Math.Abs(gap - (index == 1 ? 0 : 12)), 0, 0.5);
            }
            else
            {
                Assert.InRange(Math.Abs(bounds[index].Left - bounds[0].Left), 0, 1);
                Assert.True(bounds[index].Top >= bounds[index - 1].Bottom);
            }
        }
    }
}
