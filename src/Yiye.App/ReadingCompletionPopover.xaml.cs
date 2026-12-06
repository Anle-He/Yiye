using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using Yiye.Models;

namespace Yiye;

public partial class ReadingCompletionPopover : UserControl
{
    private string? _workId;
    private string _draftId = string.Empty;
    private bool _dateTextInvalid;

    internal event Action? Cancelled;
    internal event Action<MediaExperience>? Confirmed;

    public ReadingCompletionPopover()
    {
        InitializeComponent();
        AllureWheel.Maximum = RatingScale.AllureMaximum;
        ImmersionWheel.Maximum = RationalityWheel.Maximum = IlluminationWheel.Maximum = RatingScale.DimensionMaximum;
    }

    internal void Prepare(string workId)
    {
        _workId = workId;
        _draftId = Guid.NewGuid().ToString("N");
        CompletedOnPicker.SelectedDate = DateTime.Today;
        _dateTextInvalid = false;
        DateError.Visibility = SaveError.Visibility = Visibility.Collapsed;
        AllureWheel.Value = ImmersionWheel.Value = RationalityWheel.Value = IlluminationWheel.Value = 0;
        SetSaving(false);
    }

    internal void Enter()
    {
        AllureWheel.Focus();

        if (!SystemParameters.ClientAreaAnimation) return;
        var duration = TimeSpan.FromMilliseconds(170);
        PopoverSurface.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, duration) { FillBehavior = FillBehavior.Stop });
        PopoverOffset.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(8, 0, duration)
        {
            FillBehavior = FillBehavior.Stop,
            EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut }
        });
    }

    internal void SetSaving(bool saving)
    {
        PopoverSurface.IsEnabled = !saving;
        SaveRatingButton.Content = saving ? "正在保存…" : "保存记录";
        if (saving) SaveError.Visibility = Visibility.Collapsed;
    }

    internal void ShowSaveError()
    {
        SaveError.Text = "保存失败，日期和评分已保留。请重试。";
        SaveError.Visibility = Visibility.Visible;
        SaveRatingButton.Focus();
    }

    private DateOnly? ReadDate()
    {
        if (!_dateTextInvalid && CompletedOnPicker.SelectedDate is { } selected)
            return DateOnly.FromDateTime(selected);

        if (!_dateTextInvalid) ShowDateError("请选择读完日期");
        CompletedOnPicker.Focus();
        return null;
    }

    private void Date_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (CompletedOnPicker.SelectedDate is null) return;
        _dateTextInvalid = false;
        DateError.Visibility = Visibility.Collapsed;
    }

    private void Date_Invalid(object? sender, DatePickerDateValidationErrorEventArgs e)
    {
        _dateTextInvalid = true;
        ShowDateError("请输入有效的读完日期");
        // The picker restores its last valid text after raising this event.
        // Clear that old value after validation so it cannot be saved by mistake.
        Dispatcher.BeginInvoke(() =>
        {
            if (_dateTextInvalid) CompletedOnPicker.SelectedDate = null;
        });
    }

    private void ShowDateError(string message)
    {
        SaveError.Visibility = Visibility.Collapsed;
        DateError.Text = message;
        DateError.Visibility = Visibility.Visible;
    }

    private void Rating_Changed(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (IlluminationWheel is null) return;
        var rank = RatingScale.Calculate(AllureWheel.Score, ImmersionWheel.Score, RationalityWheel.Score, IlluminationWheel.Score);
        if (rank is not { } total)
        {
            RatingStatus.Visibility = Visibility.Collapsed;
            return;
        }

        RatingTitle.Text = total.ToString("0.0");
        AutomationProperties.SetName(RatingSummaryLabel, $"综合评分 {total:0.0}");
        RatingStatus.Visibility = Visibility.Visible;
        UIElementAutomationPeer.CreatePeerForElement(RatingSummaryLabel)?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        if (!PopoverSurface.IsEnabled || _workId is not { } workId || ReadDate() is not { } date) return;
        var now = DateTimeOffset.Now;
        Confirmed?.Invoke(new MediaExperience
        {
            Id = _draftId,
            WorkId = workId,
            CompletedOn = date,
            Allure = AllureWheel.Score,
            Immersion = ImmersionWheel.Score,
            Rationality = RationalityWheel.Score,
            Illumination = IlluminationWheel.Score,
            CreatedAt = now,
            UpdatedAt = now
        });
    }

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        base.OnPreviewKeyDown(e);
        if (e.Key != Key.Escape || CompletedOnPicker.IsDropDownOpen || !PopoverSurface.IsEnabled) return;
        Cancelled?.Invoke();
        e.Handled = true;
    }

    private void Cancel_Click(object sender, RoutedEventArgs e) => Cancelled?.Invoke();
}
