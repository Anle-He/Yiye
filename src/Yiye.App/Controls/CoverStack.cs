using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Effects;
using Yiye.Converters;
using Yiye.Models;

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
            var placeholder = new Border
            {
                Width = 136,
                Height = 204,
                CornerRadius = new CornerRadius(9),
                Background = (Brush)FindResource("AccentSoftBrush"),
                BorderBrush = (Brush)FindResource("DividerBrush"),
                BorderThickness = new Thickness(1),
                Child = new TextBlock
                {
                    Text = work?.Kind == "screen" ? "影" : "书",
                    FontSize = 25,
                    FontWeight = FontWeights.DemiBold,
                    Foreground = (Brush)FindResource("AccentBrush"),
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center
                }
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
