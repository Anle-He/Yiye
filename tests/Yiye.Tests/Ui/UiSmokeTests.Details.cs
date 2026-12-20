using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Yiye.Controls;
using Yiye.Models;
using Yiye.Operations;
using Yiye.Presentation;

namespace Yiye.Tests;

public sealed partial class UiSmokeTests
{
    private static void AssertDetailLayout(TempDatabase context, string coverPath)
    {
        var window = new MainWindow(new LibraryApplication(context.Database));
        window.DetailView.Visibility = Visibility.Visible;
        window.HomeView.Visibility = Visibility.Collapsed;
        ((ScrollViewer)Find(window, "DashboardScroll")).Visibility = Visibility.Collapsed;
        var work = new MediaWork
        {
            Id = "detail-layout", Title = "真事隐", Subtitle = "康熙废储与正史虚构", Author = "孙立天", Kind = "book",
            ExperienceCount = 1, RatedExperienceCount = 1, AggregateRank = 3.5, LatestActivityOn = new DateOnly(2026, 9, 13)
        };
        var covers = new[] { new WorkCover { WorkId = work.Id, FileName = Path.GetFileName(coverPath), FilePath = coverPath } };
        var experiences = Enumerable.Range(1, 200).Select(index => new MediaExperience
        {
            WorkId = work.Id, CompletedOn = new DateOnly(2026, 9, 1).AddDays(index),
            Allure = 3, Immersion = 4, Rationality = 5, Illumination = 4,
            Notes = $"第 {index} 次阅读的记录。这里保留当时记下的内容，之后仍可以打开查看和编辑。"
        }).ToArray();
        window.DetailView.Render(new WorkDetail(work, covers, experiences.Take(1).ToArray()));
        var scroll = (ScrollViewer)Find(window, "DetailScroll");
        var root = (Grid)window.Content;
        window.Content = null;
        root.DataContext = window;
        root.Resources = window.Resources;
        void Layout(double height)
        {
            root.Measure(new Size(1280, height));
            root.Arrange(new Rect(0, 0, 1280, height));
            root.UpdateLayout();
        }
        foreach (var height in new[] { 800d, 640d, 800d })
        {
            Layout(height);
            AssertDetailActions(window);
            AssertScrollAccess(scroll);
        }
        var allHistory = (System.Windows.Controls.Primitives.ToggleButton)Find(window, "AllHistoryToggle");
        Assert.Equal(Visibility.Collapsed, allHistory.Visibility);
        SaveSnapshot(root, "detail-single-record.png");
        foreach (var score in new double?[] { 0.9, 1.6, 2.5, 3.5, RatingScale.RankMaximum, null })
        {
            var screen = new MediaWork { Kind = "screen", Title = "中国社会史研究", AggregateRank = score };
            window.DetailView.Render(new WorkDetail(screen, [], []));
            Layout(800);
            var surface = (FrameworkElement)Find(window, "SummarySurface");
            var ring = (ScoreRing)Find(window, "DetailScoreRing");
            Assert.Equal(score.HasValue ? Visibility.Visible : Visibility.Collapsed, surface.Visibility);
            Assert.Equal(RatingScale.GetPercentage(score) ?? 0, ring.Progress);
            if (score is null) continue;
            var ink = VisualTreeHelper.GetDrawing(ring).Bounds;
            Assert.False(ink.IsEmpty);
            Assert.True(new Rect(ring.RenderSize).Contains(ink), $"Score ring clipped at {score}: {ink}");
            var center = new Point(ring.ActualWidth / 2, ring.ActualHeight / 2);
            Assert.Null(VisualTreeHelper.HitTest(ring, center));
            if (score == 0.9) Assert.True(ink.Left > center.X, "The unfilled part of the ring should be empty.");

            // Count separate arcs along the stroke, including the short third band at 1.6.
            bool HasInk(int degrees)
            {
                var angle = (degrees - 90) * Math.PI / 180;
                var radius = ring.ActualWidth * 0.39;
                var point = center + new Vector(Math.Cos(angle), Math.Sin(angle)) * radius;
                return VisualTreeHelper.HitTest(ring, point) is not null;
            }
            var bands = Enumerable.Range(0, 360).Count(angle => HasInk(angle) && !HasInk(angle - 1));
            Assert.Equal((int)Math.Ceiling(ring.Progress * 5), bands);
            if (score == 3.5) Assert.False(HasInk(342), "The arc must stop at the score.");
        }
        var coverTitle = Assert.Single(Descendants(window.DetailView.CoverAnchor!).OfType<TextBlock>(),
            text => text.Text == "中国社会史研\u2060究");
        Assert.Equal("中国社会史研究", AutomationProperties.GetName(coverTitle));
        var start = coverTitle.ContentStart.GetNextInsertionPosition(LogicalDirection.Forward)!;
        double LineAt(int index) => start.GetPositionAtOffset(index)!.GetCharacterRect(LogicalDirection.Forward).Y;
        Assert.Equal(LineAt(5), LineAt(7));
        var pending = new[]
        {
            new MediaExperience { WorkId = work.Id, StartedOn = new DateOnly(2026, 9, 9), UpdatedAt = new DateTimeOffset(2026, 9, 9, 0, 0, 0, TimeSpan.Zero) },
            new MediaExperience { WorkId = work.Id, Notes = "待完成笔记", UpdatedAt = new DateTimeOffset(2026, 9, 10, 0, 0, 0, TimeSpan.Zero) }
        };
        window.DetailView.Render(new WorkDetail(work, covers, [.. experiences, .. pending]));
        var host = new Window { Content = root, Width = 1280, Height = 800, WindowStyle = WindowStyle.None, ShowActivated = false };
        InputMethod.SetIsInputMethodEnabled(host, false);
        try
        {
            host.Show();
            host.UpdateLayout();
            var history = (ListBox)Find(window, "HistoryList");
            Assert.Equal(experiences.Length, window.DetailView.CompletedExperiences.Count);
            var pendingLatest = (ContentControl)Find(window, "LatestPendingRecord");
            Assert.Equal(pending[1].Id, Assert.IsType<ExperienceCard>(pendingLatest.Content).Id);
            var pendingDisclosure = (Expander)Find(window, "PendingRecordsDisclosure");
            Assert.False(pendingDisclosure.IsExpanded);
            Assert.Equal("全部待完成记录（2）", pendingDisclosure.Header);
            pendingDisclosure.IsExpanded = true;
            host.UpdateLayout();
            var pendingButton = Assert.Single(Descendants(history).OfType<Button>(),
                button => button.Tag is ExperienceCard card && card.Id == pending[0].Id);
            Assert.True(pendingButton.IsVisible);
            Assert.Equal(pending[0].Id, Assert.IsType<ExperienceCard>(pendingButton.Tag).Id);
            pendingDisclosure.IsExpanded = false;
            host.UpdateLayout();
            var latest = (ContentControl)Find(window, "LatestCompletedRecord");
            Assert.Equal(experiences[^1].Id, Assert.IsType<ExperienceArchiveCard>(latest.Content).Experience.Id);
            Assert.Empty(Descendants(latest).OfType<Expander>());
            Assert.Contains(Descendants(latest).OfType<TextBlock>(), note => note.Name == "ArchiveNotes" && note.IsVisible);
            Assert.Equal(2, history.Items.Count);
            Assert.Equal("全部记录（200）", allHistory.Content);
            allHistory.IsChecked = true;
            host.UpdateLayout();
            Assert.Equal(experiences.Length + 1, history.Items.Count);
            Assert.True(scroll.ScrollableHeight > 0, "Long records should expand into the page's scroll area.");
            scroll.ScrollToTop();
            host.UpdateLayout();
            Assert.Equal(0, scroll.VerticalOffset);
            history.ScrollIntoView(history.Items[2]);
            DrainDispatcher(host.Dispatcher);
            host.UpdateLayout();
            Assert.InRange(Descendants(history).OfType<Expander>().Count(expander => expander.Name == "ArchiveDisclosure"), 1, 30);
            var historyOffset = scroll.VerticalOffset;
            var first = Assert.IsType<ListBoxItem>(history.ItemContainerGenerator.ContainerFromIndex(2));
            first.RaiseEvent(new MouseWheelEventArgs(Mouse.PrimaryDevice, Environment.TickCount, -120)
            { RoutedEvent = Mouse.MouseWheelEvent });
            DrainDispatcher(host.Dispatcher);
            host.UpdateLayout();
            Assert.True(scroll.VerticalOffset > historyOffset, "The wheel over a record must scroll the detail page.");
            scroll.ScrollToBottom();
            DrainDispatcher(host.Dispatcher);
            host.UpdateLayout();
            var last = Assert.IsAssignableFrom<FrameworkElement>(history.ItemContainerGenerator.ContainerFromItem(window.DetailView.CompletedExperiences[^1]));
            AssertWithin(last, history, vertical: false);
            var lastDisclosure = Assert.Single(Descendants(last).OfType<Expander>());
            Assert.False(lastDisclosure.IsExpanded);
            lastDisclosure.IsExpanded = true;
            host.UpdateLayout();
            var edit = Assert.Single(Descendants(last).OfType<Button>());
            edit.BringIntoView();
            var frame = new DispatcherFrame();
            host.Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, new Action(() => frame.Continue = false));
            Dispatcher.PushFrame(frame);
            host.UpdateLayout();
            Assert.True(edit.IsEnabled && edit.Focusable);
            AssertWithin(edit, scroll);
            AssertScrollAccess(scroll);
            scroll.ScrollToTop();
            host.UpdateLayout();
            Assert.Contains(Descendants(latest).OfType<TextBlock>(), note => note.Name == "ArchiveNotes" && note.IsVisible);
            allHistory.IsChecked = false;
            Assert.False(window.DetailView.CompletedExperiences[^1].IsExpanded);
            Assert.Equal(2, history.Items.Count);
        }
        finally { host.Close(); window.Close(); }
    }

    private static void AssertDetailActions(MainWindow window)
    {
        var scroll = (ScrollViewer)Find(window, "DetailScroll");
        scroll.ScrollToTop();
        scroll.UpdateLayout();
        var cover = (Viewbox)Find(window, "CoverViewport");
        var information = (FrameworkElement)Find(window, "CoverPlate");
        var records = (FrameworkElement)Find(window, "DetailRecordsPanel");
        Assert.NotNull(window.DetailView.CoverImageSource);
        AssertWithin(information, scroll, vertical: false);
        AssertWithin(records, scroll, vertical: false);
        AssertNoOverlap([information, records], scroll);
        AssertWithin((TextBlock)Find(window, "DetailTitleText"), information);
        AssertWithin((FrameworkElement)Find(window, "HistoryTitle"), records);
        AssertWithin(cover, scroll, vertical: false);
        var menu = (Button)Find(window, "WorkMenuButton");
        Assert.True(menu.IsEnabled && menu.Focusable);
        AssertWithin(menu, information);
        var summary = (FrameworkElement)Find(window, "SummarySurface");
        var work = Assert.IsType<MediaWork>(window.DetailView.Work);
        Assert.Equal(work.AggregateRank.HasValue ? Visibility.Visible : Visibility.Collapsed, summary.Visibility);
        if (work.AggregateRank is { } rank)
        {
            var ring = (ScoreRing)Find(window, "DetailScoreRing");
            Assert.Equal(RatingScale.GetPercentage(rank), ring.Progress);
            Assert.False(DependencyPropertyHelper.GetValueSource(ring, ScoreRing.ProgressProperty).IsAnimated);
            var value = (TextBlock)Find(window, "DetailRankValueText");
            Assert.Equal(rank.ToString("0.0"), value.Text);
            AssertWithin(value, summary);
            AssertWithin(summary, information);
            AssertNoOverlap([summary, menu, (FrameworkElement)Find(window, "HeroInformation")], information);
        }
        var actions = (FrameworkElement)Find(window, "HeroActions");
        var buttons = Descendants(actions).OfType<Button>().ToArray();
        Assert.NotEmpty(buttons);
        AssertNoOverlap(buttons, actions);
        foreach (var button in buttons)
        {
            Assert.True(button.IsEnabled && button.Focusable);
            AssertWithin(button, actions);
            button.BringIntoView();
            scroll.UpdateLayout();
            AssertWithin(button, scroll);
        }
        scroll.ScrollToTop();
        scroll.UpdateLayout();
    }

    private static void AssertRatingTypography(Grid scores, TextBlock rank)
    {
        Assert.Equal("Georgia", rank.FontFamily.Source);
        Assert.Equal(30, rank.FontSize);
        var columns = scores.Children.OfType<StackPanel>().ToArray();
        Assert.Equal(4, columns.Length);
        foreach (var column in columns)
        {
            var name = Assert.IsType<TextBlock>(column.Children[0]);
            var number = Assert.IsType<TextBlock>(column.Children[1]);
            Assert.Equal("Monotype Corsiva, Gabriola, Palatino Linotype", name.FontFamily.Source);
            Assert.Equal(19, name.FontSize);
            var parts = name.Inlines.OfType<Run>().ToArray();
            Assert.Equal(2, parts.Length);
            Assert.Equal(3, parts[0].Text.Length);
            Assert.Equal(26, parts[0].FontSize);
            Assert.Equal(19, parts[1].FontSize);
            Assert.All(parts, part => Assert.Equal(name.FontFamily, part.FontFamily));
            Assert.Equal("Georgia", number.FontFamily.Source);
            Assert.Equal(FontNumeralAlignment.Tabular, Typography.GetNumeralAlignment(number));
            Assert.Equal(FontNumeralStyle.Lining, Typography.GetNumeralStyle(number));
            Assert.Collection(number.Inlines.OfType<Run>(),
                value => Assert.Equal(22, value.FontSize),
                maximum => Assert.Equal(14, maximum.FontSize));
        }
    }

    private static void AssertExperienceRatingTemplate(MainWindow mainWindow)
    {
        var template = (DataTemplate)mainWindow.DetailView.Resources["ExpandedArchiveRecord"];
        var presenter = new ContentPresenter
        {
            ContentTemplate = template,
            Resources = mainWindow.HomeView.Resources,
            Width = 880
        };

        void Display(MediaExperience experience)
        {
            presenter.Content = new ExperienceArchiveCard { ArchiveNumber = 1, Experience = experience, IsExpanded = true };
            presenter.Measure(new Size(presenter.Width, double.PositiveInfinity));
            presenter.Arrange(new Rect(presenter.DesiredSize));
            presenter.UpdateLayout();
        }

        Grid Scores() => Assert.IsType<Grid>(template.FindName("DimensionScores", presenter));
        Grid RatingRow() => Assert.IsType<Grid>(template.FindName("ArchiveRatingRow", presenter));
        TextBlock IncompleteMessage() => Assert.IsType<TextBlock>(template.FindName("IncompleteRating", presenter));
        string[] Values() => Descendants(Scores()).OfType<TextBlock>()
            .Select(text => new TextRange(text.ContentStart, text.ContentEnd).Text).ToArray();

        Display(new MediaExperience
        {
            WorkId = "ui-rating",
            StartedOn = new DateOnly(2026, 8, 26),
            CompletedOn = new DateOnly(2026, 8, 28),
            ProgressEntryCount = 3,
            Allure = 3,
            Immersion = 5,
            Rationality = 4,
            Illumination = 4,
            Notes = "一段需要在较窄卡片中换行展示的完成总结，评分与日期也应完整留在卡片内。"
        });
        Assert.Equal(Visibility.Visible, RatingRow().Visibility);
        var rank = Assert.IsType<TextBlock>(template.FindName("ArchiveRankValue", presenter));
        AssertRatingTypography(Scores(), rank);
        var composite = Assert.IsType<TextBlock>(mainWindow.DetailView.FindName("DetailRankValueText"));
        Assert.Equal("Georgia", composite.FontFamily.Source);
        Assert.Equal(25, composite.FontSize);
        Assert.Equal(FontNumeralAlignment.Tabular, Typography.GetNumeralAlignment(composite));
        Assert.Equal(FontNumeralStyle.Lining, Typography.GetNumeralStyle(composite));
        Assert.True(rank.TransformToAncestor(presenter).TransformBounds(new Rect(rank.RenderSize)).Right
            <= Scores().TransformToAncestor(presenter).TransformBounds(new Rect(Scores().RenderSize)).Left);
        Assert.Equal(Visibility.Collapsed, IncompleteMessage().Visibility);
        Assert.Equal(["Allure", "3 / 3", "Immersion", "5 / 5", "Rationality", "4 / 5", "Illumination", "4 / 5"], Values());
        SaveSnapshot(presenter, "experience-ratings.png");

        var latestRecord = new ContentPresenter
        {
            ContentTemplate = (DataTemplate)mainWindow.DetailView.Resources["LatestArchiveRecord"],
            Content = new ExperienceArchiveCard
            {
                ArchiveNumber = 1, LatestLabel = "最近读完",
                Experience = new MediaExperience
                {
                    WorkId = "ui-rating", CompletedOn = new DateOnly(2026, 11, 7),
                    Allure = 2, Immersion = 3, Rationality = 3, Illumination = 4
                }
            },
            Width = 880
        };
        var latestSurface = new Border
        {
            Background = (Brush)mainWindow.FindResource("SurfaceBrush"),
            Padding = new Thickness(16),
            Child = latestRecord
        };
        latestSurface.Measure(new Size(latestRecord.Width + 32, double.PositiveInfinity));
        latestSurface.Arrange(new Rect(latestSurface.DesiredSize));
        latestSurface.UpdateLayout();
        AssertRatingTypography(
            Descendants(latestSurface).OfType<Grid>().Single(grid => grid.Name == "DimensionScores"),
            Descendants(latestSurface).OfType<TextBlock>().Single(block => block.Name == "ArchiveRankValue"));
        SaveSnapshot(latestSurface, "reading-record-latest.png");

        presenter.Width = 650;
        presenter.Measure(new Size(presenter.Width, double.PositiveInfinity));
        presenter.Arrange(new Rect(presenter.DesiredSize));
        presenter.UpdateLayout();
        foreach (var name in new[] { "ArchiveNotes", "DimensionScores" })
        {
            var section = Assert.IsAssignableFrom<FrameworkElement>(template.FindName(name, presenter));
            Assert.True(section.ActualWidth > 0 && section.ActualHeight > 0, $"{name} must be rendered.");
            var bounds = section.TransformToAncestor(presenter).TransformBounds(new Rect(section.RenderSize));
            Assert.True(bounds.Left >= -0.5 && bounds.Right <= presenter.ActualWidth + 0.5,
                $"{name} overflows the archive card: bounds={bounds}, card width={presenter.ActualWidth}");
        }
        AssertRatingTypography(Scores(), rank);
        SaveSnapshot(presenter, "experience-ratings-narrow.png");

        Display(new MediaExperience { WorkId = "ui-rating", Allure = 3 });
        Assert.Equal(Visibility.Visible, RatingRow().Visibility);
        Assert.Equal(Visibility.Collapsed, IncompleteMessage().Visibility);
        Assert.Equal(["Allure", "3 / 3", "Immersion", "— / 5", "Rationality", "— / 5", "Illumination", "— / 5"], Values());
        SaveSnapshot(presenter, "experience-partial-rating.png");

        Display(new MediaExperience { WorkId = "ui-rating" });
        Assert.Equal(Visibility.Collapsed, RatingRow().Visibility);
        Assert.Equal(Visibility.Visible, IncompleteMessage().Visibility);
        Assert.Equal("未评分", IncompleteMessage().Text);

        Display(new MediaExperience { WorkId = "ui-rating", Allure = 1, Immersion = 2, Rationality = 3, Illumination = 4 });
        Assert.Equal(Visibility.Visible, Scores().Visibility);
        Assert.Equal(Visibility.Collapsed, IncompleteMessage().Visibility);
        Assert.Equal(["Allure", "1 / 3", "Immersion", "2 / 5", "Rationality", "3 / 5", "Illumination", "4 / 5"], Values());
    }
}
