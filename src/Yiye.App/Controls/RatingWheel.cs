using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace Yiye.Controls;

[TemplatePart(Name = DigitsPart, Type = typeof(StackPanel))]
public sealed class RatingWheel : RangeBase
{
    public const double StepHeight = 28;
    public const double WheelHeight = 3 * StepHeight + 2;
    private const string DigitsPart = "PART_Digits";
    private const int WheelDeltaPerStep = 120;
    private const double EndTravel = 0.24;
    private static readonly DependencyPropertyKey HasPreviousTickPropertyKey = DependencyProperty.RegisterReadOnly(
        nameof(HasPreviousTick), typeof(bool), typeof(RatingWheel), new PropertyMetadata(false));
    private static readonly DependencyPropertyKey HasNextTickPropertyKey = DependencyProperty.RegisterReadOnly(
        nameof(HasNextTick), typeof(bool), typeof(RatingWheel), new PropertyMetadata(true));

    public static readonly DependencyProperty HasPreviousTickProperty = HasPreviousTickPropertyKey.DependencyProperty;
    public static readonly DependencyProperty HasNextTickProperty = HasNextTickPropertyKey.DependencyProperty;
    private StackPanel? _digits;
    private TranslateTransform? _position;
    private DoubleAnimation? _travel;
    private readonly List<Digit> _visibleDigits = [];
    private Color _ordinaryInk;
    private Color _selectedInk;
    private double? _pressY;
    private double _pressDisplayScore;
    private bool _dragging;
    private int _wheelDelta;

    static RatingWheel()
    {
        ValueProperty.OverrideMetadata(typeof(RatingWheel), new FrameworkPropertyMetadata(0d, null, CoerceScore));
    }

    public int? Score => Value == 0 ? null : (int)Value;
    public bool HasPreviousTick => (bool)GetValue(HasPreviousTickProperty);
    public bool HasNextTick => (bool)GetValue(HasNextTickProperty);
    private double DisplayScore => _position is null ? Value : 1 - _position.Y / StepHeight;

    private static object CoerceScore(DependencyObject owner, object value)
    {
        var wheel = (RatingWheel)owner;
        return Math.Clamp(Math.Round((double)value, MidpointRounding.AwayFromZero), wheel.Minimum, wheel.Maximum);
    }

    public override void OnApplyTemplate()
    {
        StopTravel();
        base.OnApplyTemplate();
        _digits = GetTemplateChild(DigitsPart) as StackPanel;
        _position = new TranslateTransform();
        if (_digits is not null) _digits.RenderTransform = _position;
        BuildDigits();
    }

    protected override void OnMaximumChanged(double oldMaximum, double newMaximum)
    {
        base.OnMaximumChanged(oldMaximum, newMaximum);
        BuildDigits();
    }

    private void BuildDigits()
    {
        _visibleDigits.Clear();
        UpdateTickHints();
        if (_digits is null) return;
        _digits.Children.Clear();
        _ordinaryInk = (TryFindResource("MutedStrongBrush") as SolidColorBrush)?.Color ?? SystemColors.WindowTextColor;
        _selectedInk = (TryFindResource("AccentStrongBrush") as SolidColorBrush)?.Color ?? SystemColors.HighlightColor;
        var style = _digits.TryFindResource("RatingWheelDigit") as Style;
        for (var score = 0; score <= Maximum; score++)
        {
            var scale = new ScaleTransform();
            var ink = new SolidColorBrush();
            var digit = new TextBlock
            {
                Text = score == 0 ? "—" : score.ToString(), Style = style, Foreground = ink,
                RenderTransform = scale, RenderTransformOrigin = new Point(0.5, 0.5)
            };
            _visibleDigits.Add(new Digit(digit, scale, ink));
            _digits.Children.Add(new Border { Height = StepHeight, Child = digit });
        }
        StopTravel();
        SetDisplay(Value);
    }

    protected override void OnValueChanged(double oldValue, double newValue)
    {
        base.OnValueChanged(oldValue, newValue);
        UpdateTickHints();
        SettleOn(newValue);
    }

    private void UpdateTickHints()
    {
        SetValue(HasPreviousTickPropertyKey, Value > Minimum);
        SetValue(HasNextTickPropertyKey, Value < Maximum);
    }

    private void EmphasizeDigits(double displayScore)
    {
        for (var index = 0; index < _visibleDigits.Count; index++)
        {
            var digit = _visibleDigits[index];
            var distance = Math.Abs(index - displayScore);
            var emphasis = Math.Max(0, 1 - distance);
            digit.Scale.ScaleX = digit.Scale.ScaleY = 0.70 + 0.30 * emphasis;
            digit.Text.Opacity = Math.Clamp(1.0 - 0.23 * distance, 0, 1);
            digit.Ink.Color = Color.Add(Color.Multiply(_ordinaryInk, (float)(1 - emphasis)), Color.Multiply(_selectedInk, (float)emphasis));
        }
    }

    private void SetDisplay(double score)
    {
        if (_position is null) return;
        _position.Y = StepHeight * (1 - score);
        EmphasizeDigits(score);
    }

    private void SettleOn(double score)
    {
        if (_position is null) return;
        var from = DisplayScore;
        StopTravel();
        var distance = Math.Abs(score - from);
        if (!IsVisible || !SystemParameters.ClientAreaAnimation || distance < 0.005)
        {
            SetDisplay(score);
            return;
        }

        _position.Y = StepHeight * (1 - score);
        var duration = TimeSpan.FromMilliseconds(Math.Min(218, 132 + 46 * distance));
        var travel = new DoubleAnimation(StepHeight * (1 - from), _position.Y, duration)
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
            FillBehavior = FillBehavior.Stop
        };
        travel.Completed += (_, _) =>
        {
            if (_travel != travel) return;
            StopTravel();
            EmphasizeDigits(score);
        };
        _travel = travel;
        EmphasizeDigits(from);
        CompositionTarget.Rendering += TrackTravel;
        _position.BeginAnimation(TranslateTransform.YProperty, travel);
    }

    private void TrackTravel(object? sender, EventArgs e)
    {
        if (IsVisible) EmphasizeDigits(DisplayScore);
        else
        {
            StopTravel();
            SetDisplay(Value);
        }
    }

    private void StopTravel()
    {
        if (_travel is null) return;
        CompositionTarget.Rendering -= TrackTravel;
        _travel = null;
        _position?.BeginAnimation(TranslateTransform.YProperty, null);
    }

    protected override void OnMouseWheel(MouseWheelEventArgs e)
    {
        base.OnMouseWheel(e);
        if ((Keyboard.Modifiers & ModifierKeys.Control) != 0) return;
        if (_pressY is not null)
        {
            e.Handled = true;
            return;
        }
        if (!IsKeyboardFocusWithin && (!IsMouseOver || IsInsideScrollableForm())) return;
        if (e.Delta > 0 && !HasPreviousTick || e.Delta < 0 && !HasNextTick)
        {
            _wheelDelta = 0;
            return;
        }
        if (Math.Sign(e.Delta) != Math.Sign(_wheelDelta)) _wheelDelta = 0;
        _wheelDelta += e.Delta;
        var steps = _wheelDelta / WheelDeltaPerStep;
        _wheelDelta %= WheelDeltaPerStep;
        if (steps != 0) SetCurrentValue(ValueProperty, Value - steps);
        e.Handled = true;
    }

    private bool IsInsideScrollableForm()
    {
        for (var parent = VisualTreeHelper.GetParent(this); parent is not null; parent = VisualTreeHelper.GetParent(parent))
        {
            if (parent is ScrollViewer { ScrollableHeight: > 0 }) return true;
        }
        return false;
    }

    protected override void OnMouseLeave(MouseEventArgs e)
    {
        base.OnMouseLeave(e);
        _wheelDelta = 0;
    }

    protected override void OnLostKeyboardFocus(KeyboardFocusChangedEventArgs e)
    {
        base.OnLostKeyboardFocus(e);
        _wheelDelta = 0;
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        double? score = e.Key switch
        {
            Key.Up or Key.Right => Value + 1,
            Key.Down or Key.Left => Value - 1,
            Key.Home or Key.Delete => Minimum,
            Key.End => Maximum,
            _ => null
        };
        if (score is null) return;
        if (_pressY is not null) ReleaseMouseCapture();
        SetCurrentValue(ValueProperty, score.Value);
        e.Handled = true;
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonDown(e);
        Focus();
        if (!CaptureMouse()) return;
        _pressY = e.GetPosition(this).Y;
        _pressDisplayScore = Math.Clamp(DisplayScore, Minimum, Maximum);
        var displayedScore = DisplayScore;
        StopTravel();
        SetDisplay(displayedScore);
        _dragging = false;
        e.Handled = true;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (_pressY is not { } pressY) return;
        var distance = pressY - e.GetPosition(this).Y;
        if (!_dragging && Math.Abs(distance) < DragThreshold) return;
        _dragging = true;
        SetDisplay(DragPosition(distance));
        e.Handled = true;
    }

    private static double DragThreshold => Math.Min(SystemParameters.MinimumVerticalDragDistance, StepHeight / 4);

    private double DragPosition(double distance)
    {
        var raw = _pressDisplayScore + distance / StepHeight;
        var limit = Math.Clamp(raw, Minimum, Maximum);
        var spill = raw - limit;
        return limit + EndTravel * spill / (1 + Math.Abs(spill));
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonUp(e);
        if (_pressY is not { } pressY) return;
        var y = e.GetPosition(this).Y;
        var distance = pressY - y;
        var dragged = _dragging || Math.Abs(distance) >= DragThreshold;
        var adjacent = Math.Clamp(Math.Round((y - ActualHeight / 2) / StepHeight, MidpointRounding.AwayFromZero), -1, 1);
        var target = dragged ? DragPosition(distance) : Value + adjacent;
        if (dragged) SetDisplay(target);
        _pressY = null;
        ReleaseMouseCapture();
        var score = Math.Clamp(Math.Round(target, MidpointRounding.AwayFromZero), Minimum, Maximum);
        if (score == Value) SettleOn(score);
        else SetCurrentValue(ValueProperty, score);
        e.Handled = true;
    }

    protected override void OnLostMouseCapture(MouseEventArgs e)
    {
        base.OnLostMouseCapture(e);
        if (_pressY is null) return;
        _pressY = null;
        SettleOn(Value);
    }

    protected override AutomationPeer OnCreateAutomationPeer() => new RatingWheelAutomationPeer(this);

    private sealed record Digit(TextBlock Text, ScaleTransform Scale, SolidColorBrush Ink);

    private sealed class RatingWheelAutomationPeer(RatingWheel owner) : RangeBaseAutomationPeer(owner)
    {
        protected override string GetClassNameCore() => nameof(RatingWheel);
        protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Slider;
        protected override List<AutomationPeer> GetChildrenCore() => [];
        protected override string GetItemStatusCore() => owner.Score is { } score ? $"{score} 分" : "未评分";
    }
}
