using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using Yiye.Presentation;

namespace Yiye.Controls;

// A temporary copy of the same cover joins the two layouts during navigation.
public sealed class CoverMotion
{
    private FrameworkElement? _destination;
    private Canvas? _layer;

    public static Image? Find(DependencyObject root, string workId) =>
        VisualTreeSearch.Find<Image>(root, image => image is { Source: not null, IsVisible: true } && image.DataContext switch
        {
            WorkCard card => card.Id == workId,
            ShowcaseCard card => card.WorkId == workId,
            LibraryMonthPreview preview => preview.Work.Id == workId,
            _ => false
        });

    public static Rect? Bounds(FrameworkElement? element, FrameworkElement relativeTo)
    {
        if (element is null || !element.IsVisible || element.ActualWidth <= 0 || element.ActualHeight <= 0) return null;
        var bounds = element.TransformToVisual(relativeTo).TransformBounds(new Rect(element.RenderSize));
        return bounds.IntersectsWith(new Rect(relativeTo.RenderSize)) ? bounds : null;
    }

    public void Cancel()
    {
        if (_destination is not null) _destination.Opacity = 1;
        _destination = null;
        _layer?.Children.Clear();
        _layer = null;
    }

    public void Play(Canvas layer, Rect? from, FrameworkElement? destination, ImageSource? source)
    {
        Cancel();
        if (!SystemParameters.ClientAreaAnimation || from is not { } start || source is null
            || Bounds(destination, layer) is not { } end) return;
        _layer = layer;
        _destination = destination;
        destination!.Opacity = 0;
        // Keep the image's layout fixed while the cover moves between its two bounds.
        var scale = new ScaleTransform(start.Width / end.Width, start.Height / end.Height);
        var translate = new TranslateTransform(start.Left - end.Left, start.Top - end.Top);
        var image = new Image
        {
            Source = source, Stretch = Stretch.Uniform, Width = end.Width, Height = end.Height,
            RenderTransform = new TransformGroup { Children = { scale, translate } }
        };
        RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.LowQuality);
        Canvas.SetLeft(image, end.Left);
        Canvas.SetTop(image, end.Top);
        layer.Children.Add(image);
        var duration = TimeSpan.FromMilliseconds(240);
        DoubleAnimation Move(double a, double b) => new(a, b, duration)
        { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseInOut } };
        var finish = Move(translate.X, 0);
        finish.Completed += (_, _) => { if (_layer == layer && layer.Children.Contains(image)) Cancel(); };
        scale.BeginAnimation(ScaleTransform.ScaleXProperty, Move(scale.ScaleX, 1));
        scale.BeginAnimation(ScaleTransform.ScaleYProperty, Move(scale.ScaleY, 1));
        translate.BeginAnimation(TranslateTransform.YProperty, Move(translate.Y, 0));
        translate.BeginAnimation(TranslateTransform.XProperty, finish);
    }
}
