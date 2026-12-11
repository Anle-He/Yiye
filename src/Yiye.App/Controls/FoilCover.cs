using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace Yiye.Controls;

public sealed class FoilCover : Image
{
    private static readonly Duration ReturnDuration = new(TimeSpan.FromMilliseconds(140));

    private static readonly Brush Finish = Frozen(new LinearGradientBrush(
        new GradientStopCollection
        {
            new(Color.FromArgb(22, 224, 247, 255), 0),
            new(Colors.Transparent, 0.36),
            new(Color.FromArgb(34, 249, 245, 230), 0.46),
            new(Color.FromArgb(10, 159, 209, 207), 0.49),
            new(Colors.Transparent, 0.63),
            new(Color.FromArgb(25, 16, 32, 46), 1)
        },
        new Point(0, 0), new Point(1, 0.86)));

    private static readonly Pen Edge = Frozen(new Pen(new LinearGradientBrush(
        new GradientStopCollection
        {
            new(Color.FromArgb(205, 250, 254, 255), 0),
            new(Color.FromArgb(110, 198, 228, 215), 0.53),
            new(Color.FromArgb(125, 23, 47, 52), 1)
        },
        new Point(0, 0), new Point(1, 1)), 1));

    private readonly LinearGradientBrush _glint = new(
        new GradientStopCollection
        {
            new(Colors.Transparent, 0.25),
            new(Color.FromArgb(32, 171, 241, 240), 0.4),
            new(Color.FromArgb(101, 255, 251, 232), 0.50),
            new(Color.FromArgb(30, 193, 215, 252), 0.59),
            new(Colors.Transparent, 0.75)
        },
        new Point(0, 0), new Point(1, 0.5)) { Opacity = 0 };
    private readonly SkewTransform _tilt = new();
    private readonly TranslateTransform _lift = new();
    private readonly bool _prominent;
    private FrameworkElement _movingSurface;

    public FoilCover() : this(prominent: false) { }

    public event EventHandler? SourceChanged;

    internal FoilCover(bool prominent)
    {
        _prominent = prominent;
        _movingSurface = this;
        MoveWith(this);
        if (prominent)
        {
            _glint.GradientStops[1].Color = Color.FromArgb(48, 171, 241, 240);
            _glint.GradientStops[2].Color = Color.FromArgb(140, 255, 251, 232);
            _glint.GradientStops[3].Color = Color.FromArgb(47, 193, 215, 252);
        }
        Unloaded += (_, _) => Rest(animate: false);
    }

    internal void MoveWith(FrameworkElement surface)
    {
        if (_movingSurface != surface) _movingSurface.ClearValue(RenderTransformProperty);
        _movingSurface = surface;
        surface.RenderTransformOrigin = new Point(0.5, 0.5);
        surface.RenderTransform = new TransformGroup { Children = { _tilt, _lift } };
    }

    protected override void OnPropertyChanged(DependencyPropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);
        if (e.Property == SourceProperty) SourceChanged?.Invoke(this, EventArgs.Empty);
    }

    protected override void OnRender(DrawingContext drawingContext)
    {
        base.OnRender(drawingContext);
        if (Source is null || ActualWidth < 2 || ActualHeight < 2) return;

        var cover = new Rect(new Point(), RenderSize);
        drawingContext.DrawRectangle(Finish, null, cover);
        drawingContext.DrawRectangle(_glint, null, cover);
        cover.Inflate(-0.5, -0.5);
        drawingContext.DrawRectangle(null, Edge, cover);
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (Source is null || _movingSurface.ActualWidth <= 0 || _movingSurface.ActualHeight <= 0
            || !SystemParameters.ClientAreaAnimation
            || VisualTreeHelper.GetParent(_movingSurface) is not UIElement frame) return;

        StopAnimations();

        // Measure against the untransformed frame so changing the tilt does not move its own reference point.
        var position = e.GetPosition(frame) - VisualTreeHelper.GetOffset(_movingSurface);
        var x = Math.Clamp(position.X / _movingSurface.ActualWidth, 0, 1) - 0.5;
        var y = Math.Clamp(position.Y / _movingSurface.ActualHeight, 0, 1) - 0.5;
        var offset = new Vector(x * 0.65, y * 0.55);
        _glint.StartPoint = new Point(0, 0.25) + offset;
        _glint.EndPoint = new Point(1, 0.75) + offset;
        _glint.Opacity = 1;
        _tilt.AngleX = x * (_prominent ? 4.5 : 2.8);
        _tilt.AngleY = -y * (_prominent ? 3.2 : 2.0);
        _lift.Y = _prominent ? -3 : -1.5;
    }

    protected override void OnMouseLeave(MouseEventArgs e)
    {
        base.OnMouseLeave(e);
        Rest(animate: SystemParameters.ClientAreaAnimation);
    }

    private void StopAnimations()
    {
        _glint.BeginAnimation(Brush.OpacityProperty, null);
        _tilt.BeginAnimation(SkewTransform.AngleXProperty, null);
        _tilt.BeginAnimation(SkewTransform.AngleYProperty, null);
        _lift.BeginAnimation(TranslateTransform.YProperty, null);
    }

    private void Rest(bool animate)
    {
        if (!animate)
        {
            StopAnimations();
            _glint.Opacity = 0;
            _tilt.AngleX = 0;
            _tilt.AngleY = 0;
            _lift.Y = 0;
            return;
        }

        static DoubleAnimation ToZero() => new(0, ReturnDuration)
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
        };

        _glint.BeginAnimation(Brush.OpacityProperty, ToZero());
        _tilt.BeginAnimation(SkewTransform.AngleXProperty, ToZero());
        _tilt.BeginAnimation(SkewTransform.AngleYProperty, ToZero());
        _lift.BeginAnimation(TranslateTransform.YProperty, ToZero());
    }

    private static T Frozen<T>(T value) where T : Freezable
    {
        value.Freeze();
        return value;
    }
}
