using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Yiye.Controls;
using Yiye.Models;
using Yiye.Presentation;

namespace Yiye.Tests;

public sealed partial class UiSmokeTests
{
    private static Border[] AssertAuthorShelfVisuals(Yiye.Views.DashboardView view)
    {
        var cloud = (ItemsControl)view.FindName("AuthorShelf");
        Assert.Equal(view.Overview.TopAuthors.Count, cloud.Items.Count);
        Assert.InRange(cloud.Items.Count, 0, 8);
        if (cloud.Items.Count == 0)
        {
            var authorSection = (FrameworkElement)view.FindName("DashboardAuthorRanking");
            Assert.Equal(Visibility.Collapsed, authorSection.Visibility);
            return [];
        }

        var layout = Assert.Single(Descendants(cloud).OfType<AuthorShelfPanel>());
        var containers = layout.Children.OfType<FrameworkElement>().ToArray();
        var visible = containers.Where(container => container.Visibility == Visibility.Visible).ToArray();
        Assert.InRange(visible.Length, 1, cloud.Items.Count);
        Assert.Equal(view.Overview.TopAuthors.Take(visible.Length), visible.Select(container => (AuthorCard)container.DataContext));
        Assert.All(containers.Skip(visible.Length), container => Assert.Equal(Visibility.Hidden, container.Visibility));
        AssertNoOverlap(visible, layout);
        var words = visible.Select(container => Assert.Single(Descendants(container).OfType<Border>(), border => border.Name == "AuthorSpine")).ToArray();
        foreach (var word in words)
        {
            var card = Assert.IsType<AuthorCard>(word.DataContext);
            var label = Assert.Single(Descendants(word).OfType<TextBlock>(), text => text.Name == "AuthorSpineLabel");
            Assert.Equal(card.SpineLabel, label.Text);
            Assert.True(word.Focusable);
            AssertWithin(word, cloud);
            AssertWithin(label, word);
            var summary = $"{card.Author}\n{card.Score:0.0} / 5.0（已评 {card.Value.WorkCount} 本）";
            Assert.Equal(summary, System.Windows.Automation.AutomationProperties.GetName(word));
        }
        AssertNoOverlap(words, cloud);
        return words;
    }

    private static void AssertAuthorShelfLayouts(Yiye.Views.DashboardView view, DashboardShowcaseItem[] samples)
    {
        var panel = (FrameworkElement)view.FindName("DashboardShowcasePanel");
        var cloud = (ItemsControl)view.FindName("AuthorShelf");
        var candidates = Enumerable.Range(1, 10).Select(index => new DashboardAuthorRank
        {
            Position = index,
            Author = new[] { "孙立天", "加西亚·马尔克斯", "林晓光", "余华", "Jane Austen", "村上春树", "齐格蒙特·鲍曼", "毛姆", "鲁迅", "沈从文" }[index - 1],
            WorkCount = 1, RatingCount = 1, Score = 4.2
        }).ToArray();
        void RenderAuthors(IEnumerable<DashboardAuthorRank> authors)
        {
            view.Render([new MediaWork { Id = "sample", Title = "作品", Kind = "book" }],
                new DashboardShowcase { CompletedWorks = samples, TopAuthors = authors.ToArray() });
        }
        void Layout()
        {
            for (var pass = 0; pass < 2; pass++)
            {
                panel.Measure(new Size(1500, double.PositiveInfinity));
                panel.Arrange(new Rect(0, 0, 1500, panel.DesiredSize.Height));
                panel.UpdateLayout();
            }
        }
        cloud.Width = 420;
        foreach (var count in new[] { 8, 0, 1, 3, 8 })
        {
            RenderAuthors(candidates.Take(count));
            Layout();
            Assert.Equal(count, AssertAuthorShelfVisuals(view).Length);
        }
        RenderAuthors(candidates);
        cloud.Width = 120;
        Layout();
        var narrow = AssertAuthorShelfVisuals(view);
        Assert.InRange(narrow.Length, 1, 7);
        var positions = narrow.Select(word => word.TransformToAncestor(cloud).TransformBounds(new Rect(word.RenderSize))).ToArray();
        for (var repeat = 0; repeat < 3; repeat++)
        {
            panel.InvalidateMeasure();
            Layout();
            var words = AssertAuthorShelfVisuals(view);
            Assert.Equal(positions, words.Select(word => word.TransformToAncestor(cloud).TransformBounds(new Rect(word.RenderSize))));
        }
        cloud.Width = 420;
        Layout();
        var mixed = AssertAuthorShelfVisuals(view);
        Assert.Equal(8, mixed.Length);
        Assert.Contains(mixed, word => ((AuthorCard)word.DataContext).IsShortCjk);
        Assert.Contains(mixed, word => ((AuthorCard)word.DataContext).IsRotatedLabel);
        Assert.Equal("马\n尔\n克\n斯", view.Overview.TopAuthors.Single(card => card.Author == "加西亚·马尔克斯").SpineLabel);
        Assert.Equal("鲍\n曼", view.Overview.TopAuthors.Single(card => card.Author == "齐格蒙特·鲍曼").SpineLabel);
        SaveSnapshot(panel, "author-shelf-mixed-directions.png");

        RenderAuthors(new[] { "托马斯·曼", "海因里希·曼", "曼" }.Select((name, index) => new DashboardAuthorRank
        {
            Position = index + 1, Author = name, WorkCount = 1, RatingCount = 1, Score = 4.2
        }));
        Layout();
        Assert.Equal(3, AssertAuthorShelfVisuals(view).Length);
        Assert.All(view.Overview.TopAuthors, author => Assert.Equal(author.Author, author.SpineName));

        RenderAuthors([new DashboardAuthorRank
        { Position = 1, Author = "一位名字很长的作者，完整姓名和评分可在提示中阅读", WorkCount = 2, RatingCount = 2, Score = 4.2 }]);
        cloud.Width = 160;
        Layout();
        var longName = Assert.Single(AssertAuthorShelfVisuals(view));
        Assert.Equal(TextTrimming.CharacterEllipsis,
            Assert.Single(Descendants(longName).OfType<TextBlock>(), text => text.Name == "AuthorSpineLabel").TextTrimming);
        SaveSnapshot(panel, "author-shelf-long-name.png");
        cloud.Width = double.NaN;
    }

    private static void AssertAuthorShelfKeyboard(Yiye.Views.DashboardView view, Window host, Button nextControl)
    {
        var score = (TextBlock)view.FindName("AuthorSpotlightScore");
        void AssertAuthorScore(Border focusedWord)
        {
            SettleAnimations();
            var card = Assert.IsType<AuthorCard>(focusedWord.DataContext);
            Assert.Equal(Visibility.Visible, score.Visibility);
            Assert.Equal(card.SpotlightSummary, score.Text);
            var heading = (Grid)view.FindName("AuthorHeadingPanel");
            AssertWithin(score, heading);
        }

        var cloud = (ItemsControl)view.FindName("AuthorShelf");
        var oldWidth = host.Width;
        var oldHeight = host.Height;
        var wasHitTestVisible = cloud.IsHitTestVisible;
        try
        {
            // Keep the desktop pointer from taking over the score while testing keyboard focus.
            cloud.IsHitTestVisible = false;
            var word = AssertAuthorShelfVisuals(view)[0];
            host.Activate();
            Assert.True(nextControl.Focus());
            SettleAnimations();
            var surface = Assert.IsType<Border>(word.Child);
            var restingHitBounds = word.TransformToAncestor(cloud).TransformBounds(new Rect(word.RenderSize));
            var restingTop = surface.TranslatePoint(new Point(), word).Y;
            Assert.True(word.Focus());
            Assert.True(word.IsKeyboardFocused);
            AssertAuthorScore(word);
            Assert.Equal(restingHitBounds, word.TransformToAncestor(cloud).TransformBounds(new Rect(word.RenderSize)));
            Assert.True(surface.TranslatePoint(new Point(), word).Y < restingTop);
            var escape = new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(word), Environment.TickCount, Key.Escape)
            { RoutedEvent = Keyboard.PreviewKeyDownEvent };
            word.RaiseEvent(escape);
            Assert.True(escape.Handled);
            Assert.Equal(Visibility.Collapsed, score.Visibility);
            Assert.True(nextControl.Focus());
            Assert.True(word.Focus());
            AssertAuthorScore(word);
            Assert.True(nextControl.Focus());
            Assert.Equal(Visibility.Collapsed, score.Visibility);

            host.Width = 1600;
            host.Height = 800;
            cloud.Width = 420;
            host.UpdateLayout();
            SettleAnimations();
            var words = AssertAuthorShelfVisuals(view);
            Assert.Equal(8, words.Length);
            var longName = Assert.Single(words, item => ((AuthorCard)item.DataContext).Author == "加西亚·马尔克斯");
            Assert.True(longName.Focus());
            AssertAuthorScore(longName);
            var lastWord = words[^1];
            Assert.True(lastWord.Focus());
            AssertAuthorScore(lastWord);
            cloud.Width = 60;
            host.UpdateLayout();
            SettleAnimations();
            Assert.False(lastWord.IsVisible);
            Assert.Equal(Visibility.Collapsed, score.Visibility);
        }
        finally
        {
            cloud.IsHitTestVisible = wasHitTestVisible;
            cloud.Width = double.NaN;
            host.Width = oldWidth;
            host.Height = oldHeight;
            host.UpdateLayout();
            nextControl.Focus();
        }
    }
}
