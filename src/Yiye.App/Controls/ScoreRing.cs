using System.Windows;
using System.Windows.Media;

namespace Yiye.Controls;

public sealed class ScoreRing : FrameworkElement
{
    private const double GapDegrees = 7.6;
    private static readonly Pen[] SegmentPens =
    [
        CreatePen(0xF0, 0x52, 0x66),
        CreatePen(0xF7, 0xB9, 0x28),
        CreatePen(0x2E, 0xBF, 0x80),
        CreatePen(0x34, 0x8F, 0xF2),
        CreatePen(0x98, 0x56, 0xE7)
    ];
    private static readonly (double Fraction, double Offset)[] Fold =
    [
        (0.24, 0), (0.52, -3.2), (0.78, 0), (1, 0)
    ];

    public static readonly DependencyProperty ProgressProperty = DependencyProperty.Register(
        nameof(Progress), typeof(double), typeof(ScoreRing),
        new FrameworkPropertyMetadata(0d, FrameworkPropertyMetadataOptions.AffectsRender));

    public double Progress
    {
        get => (double)GetValue(ProgressProperty);
        set => SetValue(ProgressProperty, value);
    }

    protected override void OnRender(DrawingContext drawingContext)
    {
        base.OnRender(drawingContext);
        var radius = Math.Min(ActualWidth, ActualHeight) / 2 - 5;
        if (radius <= 0 || !double.IsFinite(Progress) || Progress <= 0) return;

        var center = new Point(ActualWidth / 2, ActualHeight / 2);
        var filledSegments = Math.Min(1, Progress) * SegmentPens.Length;
        var last = (int)Math.Ceiling(filledSegments) - 1;
        var segmentAngle = 360d / SegmentPens.Length;

        for (var index = 0; index <= last; index++)
        {
            var start = -90 + index * segmentAngle + GapDegrees / 2;
            var sweep = (segmentAngle - GapDegrees) * Math.Min(1, filledSegments - index);
            var path = new StreamGeometry();
            using (var figure = path.Open())
            {
                figure.BeginFigure(PointOnCircle(center, radius, start), isFilled: false, isClosed: false);
                if (index == last)
                {
                    var foldScale = radius / 33 * Math.Min(1, sweep / 16);
                    foreach (var (fraction, offset) in Fold)
                        figure.LineTo(PointOnCircle(center, radius + offset * foldScale, start + fraction * sweep),
                            isStroked: true, isSmoothJoin: false);
                }
                else
                {
                    figure.ArcTo(PointOnCircle(center, radius, start + sweep), new Size(radius, radius),
                        rotationAngle: 0, isLargeArc: false, sweepDirection: SweepDirection.Clockwise,
                        isStroked: true, isSmoothJoin: false);
                }
            }
            path.Freeze();
            drawingContext.DrawGeometry(null, SegmentPens[index], path);
        }
    }

    private static Point PointOnCircle(Point center, double radius, double degrees)
    {
        var angle = degrees * Math.PI / 180;
        return new Point(center.X + radius * Math.Cos(angle), center.Y + radius * Math.Sin(angle));
    }

    private static Pen CreatePen(byte red, byte green, byte blue)
    {
        var pen = new Pen(new SolidColorBrush(Color.FromRgb(red, green, blue)), 2.8)
        {
            StartLineCap = PenLineCap.Round,
            EndLineCap = PenLineCap.Round,
            LineJoin = PenLineJoin.Round
        };
        pen.Freeze();
        return pen;
    }
}
