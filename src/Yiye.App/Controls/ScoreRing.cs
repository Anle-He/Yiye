using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace Yiye.Controls;

public sealed class ScoreRing : FrameworkElement
{
    private const double Diameter = 88;
    private const double Radius = 34.5;
    private const double HalfWidth = 1.95;
    private const double GapDegrees = 10.5;
    private const double SegmentDegrees = 360d / 5;
    private const double ArcDegrees = SegmentDegrees - GapDegrees;
    private static readonly GeometryDrawing[] Bands =
    [
        CreateBand(0, "#A34431", "#CA6444", "#AC4935"),
        CreateBand(1, "#B47628", "#D99F43", "#BE832C"),
        CreateBand(2, "#6F763C", "#909655", "#7C8046"),
        CreateBand(3, "#355F64", "#528E8C", "#417579"),
        CreateBand(4, "#7A455D", "#AC687D", "#87506A")
    ];

    public static readonly DependencyProperty ProgressProperty = DependencyProperty.Register(
        nameof(Progress), typeof(double), typeof(ScoreRing),
        new FrameworkPropertyMetadata(0d, FrameworkPropertyMetadataOptions.AffectsRender));

    private static readonly DependencyProperty RevealProperty = DependencyProperty.Register(
        "Reveal", typeof(double), typeof(ScoreRing),
        new FrameworkPropertyMetadata(1d, FrameworkPropertyMetadataOptions.AffectsRender));

    public double Progress
    {
        get => (double)GetValue(ProgressProperty);
        set => SetValue(ProgressProperty, value);
    }

    internal void PlayEntrance()
    {
        BeginAnimation(RevealProperty, SystemParameters.ClientAreaAnimation && Progress > 0
            ? new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(560))
            {
                EasingFunction = new SineEase { EasingMode = EasingMode.EaseOut },
                FillBehavior = FillBehavior.Stop
            }
            : null);
    }

    protected override void OnRender(DrawingContext drawingContext)
    {
        base.OnRender(drawingContext);
        var scale = Math.Min(ActualWidth, ActualHeight) / Diameter;
        if (scale <= 0 || !double.IsFinite(Progress) || Progress <= 0) return;

        var filled = Math.Min(1, Progress) * Bands.Length;
        var visible = filled * (double)GetValue(RevealProperty);
        drawingContext.PushTransform(new MatrixTransform(scale, 0, 0, scale, ActualWidth / 2, ActualHeight / 2));
        for (var i = 0; i < visible; i++)
        {
            if (visible - i >= 1)
            {
                drawingContext.DrawDrawing(Bands[i]);
                continue;
            }

            // Only the score's unfinished band tapers. Earlier bands keep their round caps as they appear.
            var arc = CreateArc(i, (visible - i) * ArcDegrees, tapered: filled - i < 1);
            drawingContext.DrawGeometry(Bands[i].Brush, null, arc);
        }
        drawingContext.Pop();
    }

    private static GeometryDrawing CreateBand(int index, string dark, string light, string end)
    {
        static Color Tone(string hex) => (Color)ColorConverter.ConvertFromString(hex);
        var start = StartAngle(index);
        var brush = new LinearGradientBrush(new GradientStopCollection
        {
            new(Tone(dark), 0), new(Tone(light), 0.54), new(Tone(end), 1)
        }, PointAt(start, Radius), PointAt(start + ArcDegrees, Radius))
        { MappingMode = BrushMappingMode.Absolute };
        var band = new GeometryDrawing(brush, null, CreateArc(index, ArcDegrees, tapered: false));
        band.Freeze();
        return band;
    }

    private static Geometry CreateArc(int index, double sweep, bool tapered)
    {
        const double outer = Radius + HalfWidth;
        const double inner = Radius - HalfWidth;
        var start = StartAngle(index);
        var end = start + sweep;
        // Limit the taper to the last ~10 px and shorten it for scores just past a band boundary.
        var taper = tapered ? Math.Min(17, sweep * 0.8) : 0;
        var shoulder = end - taper;
        var cap = new Size(HalfWidth, HalfWidth);
        var path = new StreamGeometry();
        using (var figure = path.Open())
        {
            figure.BeginFigure(PointAt(start, outer), isFilled: true, isClosed: true);
            figure.ArcTo(PointAt(shoulder, outer), new Size(outer, outer), 0, false, SweepDirection.Clockwise, true, false);
            if (tapered)
            {
                var handle = shoulder + taper * 0.4;
                var tip = end - taper * 0.24;
                figure.BezierTo(PointAt(handle, outer), PointAt(tip, Radius + 0.5), PointAt(end, Radius), true, false);
                figure.BezierTo(PointAt(tip, Radius - 0.5), PointAt(handle, inner), PointAt(shoulder, inner), true, false);
            }
            else
            {
                figure.ArcTo(PointAt(end, inner), cap, 0, false, SweepDirection.Clockwise, true, false);
            }
            figure.ArcTo(PointAt(start, inner), new Size(inner, inner), 0, false, SweepDirection.Counterclockwise, true, false);
            figure.ArcTo(PointAt(start, outer), cap, 0, false, SweepDirection.Clockwise, true, false);
        }
        path.Freeze();
        return path;
    }

    private static double StartAngle(int index) => -90 + GapDegrees / 2 + index * SegmentDegrees;

    private static Point PointAt(double degrees, double radius)
    {
        var angle = degrees * Math.PI / 180;
        return new Point(radius * Math.Cos(angle), radius * Math.Sin(angle));
    }
}
