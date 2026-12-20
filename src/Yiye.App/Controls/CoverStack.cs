using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Effects;
using Yiye.Converters;
using Yiye.Models;
using Yiye.Presentation;

namespace Yiye.Controls;

public sealed class CoverStack : Canvas
{
    public FrameworkElement? PrimaryCover { get; private set; }
    public ImageSource? PrimaryImageSource { get; private set; }
    public void Render(MediaWork? work, IReadOnlyList<WorkCover> covers)
    {
        Children.Clear();
        PrimaryCover = null;
        PrimaryImageSource = null;
        if (work is null || covers.Count == 0)
        {
            var isScreen = work?.Kind == "screen";
            var contentGrid = new Grid();
            contentGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            contentGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            contentGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            var authorText = new TextBlock
            {
                Text = work?.Author ?? string.Empty,
                FontSize = 11,
                Foreground = (Brush)FindResource("MutedStrongBrush"),
                TextTrimming = TextTrimming.CharacterEllipsis,
                Visibility = string.IsNullOrWhiteSpace(work?.Author) ? Visibility.Collapsed : Visibility.Visible
            };
            Grid.SetRow(authorText, 0);
            contentGrid.Children.Add(authorText);

            var title = work?.Title ?? (isScreen ? "影" : "书");
            var titleText = new TextBlock
            {
                Text = CoverText.KeepLastPair(title),
                FontFamily = (FontFamily)FindResource("YiyeSerifFont"),
                FontSize = 17,
                FontWeight = FontWeights.Bold,
                Foreground = (Brush)FindResource("TextBrush"),
                TextWrapping = TextWrapping.Wrap,
                TextTrimming = TextTrimming.CharacterEllipsis,
                VerticalAlignment = VerticalAlignment.Center,
                MaxHeight = 112
            };
            AutomationProperties.SetName(titleText, title);
            Grid.SetRow(titleText, 1);
            contentGrid.Children.Add(titleText);

            var footer = new DockPanel { LastChildFill = false };
            var icon = new Control
            {
                Template = (ControlTemplate)FindResource(isScreen ? "YiyeScreenGlyph" : "YiyeBookGlyph"),
                Style = (Style)FindResource("YiyeDecorativeGlyph"),
                Width = 18,
                Height = 18,
                Foreground = (Brush)FindResource(isScreen ? "ScreenAccentBrush" : "AccentStrongBrush"),
                Opacity = 0.85
            };
            DockPanel.SetDock(icon, Dock.Right);
            footer.Children.Add(icon);
            var rule = new Border
            {
                Width = 24,
                Height = 1.5,
                VerticalAlignment = VerticalAlignment.Center,
                Background = (Brush)FindResource("MutedStrongBrush"),
                Opacity = 0.5
            };
            DockPanel.SetDock(rule, Dock.Left);
            footer.Children.Add(rule);
            Grid.SetRow(footer, 2);
            contentGrid.Children.Add(footer);

            var placeholder = new Border
            {
                Width = 136,
                Height = 204,
                CornerRadius = new CornerRadius(6),
                Padding = new Thickness(18, 14, 13, 13),
                Background = (Brush)FindResource(isScreen ? "ScreenPlaceholderBrush" : "BookPlaceholderBrush"),
                BorderBrush = (Brush)FindResource("DividerBrush"),
                BorderThickness = new Thickness(1),
                Effect = new DropShadowEffect
                {
                    BlurRadius = 10,
                    ShadowDepth = 2,
                    Opacity = 0.16
                },
                Child = contentGrid
            };
            Canvas.SetLeft(placeholder, 8);
            Canvas.SetTop(placeholder, 5);
            Children.Add(placeholder);
            PrimaryCover = placeholder;
            AddCoverBadge("+");
            return;
        }

        var visible = covers.Take(3).Reverse().ToList();
        foreach (var cover in visible)
        {
            var position = Math.Min(cover.SortOrder, 2);
            var (left, top, angle) = position switch
            {
                0 => (8d, 5d, 0d),
                1 => (11d, 5d, 2.5d),
                _ => (5d, 5d, -2.5d)
            };
            var image = position == 0 ? new FoilCover(prominent: true) : new Image();
            image.Source = new CoverImageConverter().Convert(
                cover.FilePath,
                typeof(ImageSource),
                position == 0 ? 320 : 216,
                CultureInfo.InvariantCulture) as ImageSource;
            image.Stretch = Stretch.UniformToFill;
            var card = new Border
            {
                Width = 136,
                Height = 204,
                CornerRadius = new CornerRadius(8),
                Background = new SolidColorBrush(Color.FromRgb(232, 236, 233)),
                BorderBrush = (Brush)FindResource("DividerBrush"),
                BorderThickness = new Thickness(1),
                ClipToBounds = true,
                RenderTransformOrigin = new Point(0.5, 0.5),
                RenderTransform = new RotateTransform(angle),
                Effect = new DropShadowEffect
                {
                    BlurRadius = position == 0 ? 12 : 9,
                    ShadowDepth = position == 0 ? 3 : 2,
                    Opacity = position == 0 ? 0.21 : 0.16
                },
                Child = image
            };
            Canvas.SetLeft(card, left);
            Canvas.SetTop(card, top);
            Children.Add(card);
            if (image is FoilCover foil)
            {
                foil.MoveWith(card);
                PrimaryCover = card;
                PrimaryImageSource = image.Source;
            }
        }
        if (covers.Count > 1)
        {
            AddCoverBadge(covers.Count.ToString());
        }
    }

    private void AddCoverBadge(string text)
    {
        var badge = new Border
        {
            MinWidth = 25,
            Height = 25,
            Padding = new Thickness(6, 0, 6, 0),
            CornerRadius = new CornerRadius(13),
            Background = (Brush)FindResource("AccentBrush"),
            BorderBrush = Brushes.White,
            BorderThickness = new Thickness(2),
            Child = new TextBlock
            {
                Text = text,
                Foreground = Brushes.White,
                FontSize = 12,
                FontWeight = FontWeights.DemiBold,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            }
        };
        Canvas.SetRight(badge, 0);
        Canvas.SetBottom(badge, 1);
        Children.Add(badge);
    }
}
