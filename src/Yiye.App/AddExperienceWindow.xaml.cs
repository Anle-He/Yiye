using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using Yiye.Behaviors;
using Yiye.Controls;
using Yiye.Models;
using Yiye.Presentation;

namespace Yiye;

public partial class AddExperienceWindow : Window
{
    private readonly string _workId;
    private readonly string _kind;
    private readonly MediaExperience? _existing;
    private readonly DateInput _date;

    public AddExperienceWindow(string workId, string kind, MediaExperience? existing = null, IReadOnlyList<HistoricalProgressEntry>? progress = null)
    {
        _workId = workId;
        _kind = kind;
        _existing = existing;
        InitializeComponent();
        Loaded += (_, _) =>
        {
            var area = SystemParameters.WorkArea;
            Width = Math.Min(824, Math.Max(MinWidth, (Owner?.ActualWidth ?? area.Width) - 40));
            Height = Math.Min(525, Math.Max(MinHeight, (Owner?.ActualHeight ?? area.Height) - 40));
            MaxWidth = Math.Max(MinWidth, area.Width);
            MaxHeight = Math.Max(MinHeight, area.Height);
        };
        var editingCompleted = existing?.CompletedOn is not null;
        Title = editingCompleted
            ? (kind == "book" ? "编辑本次阅读" : "编辑本次观看")
            : (kind == "book" ? "记一次阅读" : "记一次观看");
        EndDateLabel.Text = kind == "book" ? "读完日期" : "看完日期";
        _date = new(CompletedOnPicker, () => ShowDateError($"请输入有效的{EndDateLabel.Text}"), date =>
        {
            if (_existing?.StartedOn is { } start && DateOnly.FromDateTime(date) < start)
                ShowDateError($"{EndDateLabel.Text}不能早于开始日期");
            else DateError.Visibility = Visibility.Collapsed;
        });
        CompletedOnPicker.SelectedDate = existing?.CompletedOn?.ToDateTime(TimeOnly.MinValue) ?? DateTime.Today;
        NotesBox.Text = existing?.Notes ?? string.Empty;
        InitializeRating(AllureWheel, RatingScale.AllureMaximum, existing?.Allure);
        InitializeRating(ImmersionWheel, RatingScale.DimensionMaximum, existing?.Immersion);
        InitializeRating(RationalityWheel, RatingScale.DimensionMaximum, existing?.Rationality);
        InitializeRating(IlluminationWheel, RatingScale.DimensionMaximum, existing?.Illumination);
        DeleteButton.Visibility = existing is not null ? Visibility.Visible : Visibility.Collapsed;
        if (existing is not null && !editingCompleted)
        {
            Title = kind == "book" ? "完成这次阅读" : "完成这次观看";
        }
        HistoricalProgressPanel.Visibility = progress?.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        HistoricalProgressText.Text = string.Join("\n\n", (progress ?? []).Select(entry => new ProgressCard(entry).DisplayText));
    }

    public MediaExperience? Experience { get; private set; }
    public bool DeleteRequested { get; private set; }

    private void Form_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        var wide = e.NewSize.Width >= 680;
        CompletionPanel.ColumnDefinitions[1].Width = new GridLength(wide ? 24 : 0);
        CompletionPanel.ColumnDefinitions[2].Width = wide ? new GridLength(1.1, GridUnitType.Star) : new GridLength(0);
        Grid.SetColumn(RatingSection, wide ? 2 : 0);
        Grid.SetRow(RatingSection, wide ? 0 : 1);
        Grid.SetRowSpan(RatingSection, wide ? 3 : 1);
        Grid.SetRow(NotesSection, wide ? 1 : 2);
        Grid.SetRow(HistoricalProgressPanel, wide ? 2 : 3);
        RatingSection.Margin = wide ? new Thickness() : new Thickness(0, 18, 0, 0);
    }

    private void ShowDateError(string message)
    {
        DateError.Text = message;
        DateError.Visibility = Visibility.Visible;
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        if (CompletedOnPicker.IsKeyboardFocusWithin) SaveButton.Focus();
        if (_date.IsInvalid || CompletedOnPicker.SelectedDate is not { } selected)
        {
            if (!_date.IsInvalid) ShowDateError($"请选择{EndDateLabel.Text}");
            CompletedOnPicker.Focus();
            return;
        }
        var startedOn = _existing?.StartedOn;
        var completedOn = DateOnly.FromDateTime(selected);
        if (completedOn < startedOn)
        {
            ShowDateError($"{EndDateLabel.Text}不能早于开始日期");
            CompletedOnPicker.Focus();
            return;
        }

        var now = DateTimeOffset.Now;
        Experience = new MediaExperience
        {
            Id = _existing?.Id ?? Guid.NewGuid().ToString("N"),
            WorkId = _workId,
            StartedOn = startedOn,
            CompletedOn = completedOn,
            Allure = AllureWheel.Score,
            Immersion = ImmersionWheel.Score,
            Rationality = RationalityWheel.Score,
            Illumination = IlluminationWheel.Score,
            Notes = !string.IsNullOrWhiteSpace(NotesBox.Text) ? NotesBox.Text.Trim() : null,
            CreatedAt = _existing?.CreatedAt ?? now,
            UpdatedAt = now
        };
        DialogResult = true;
    }

    private void Delete_Click(object sender, RoutedEventArgs e)
    {
        if (_existing is null)
        {
            return;
        }

        var progressCount = _existing.ProgressEntryCount;
        var detail = progressCount == 0 ? string.Empty : $"\n这次的 {progressCount} 条进度记录也会一并删除。";
        var choice = MessageBox.Show(
            this,
            $"删除这次{(_kind == "book" ? "阅读" : "观看")}记录？{detail}\n\n删除后无法恢复。",
            "删除记录",
            MessageBoxButton.YesNo,
            MessageBoxImage.Warning);
        if (choice != MessageBoxResult.Yes)
        {
            return;
        }

        DeleteRequested = true;
        DialogResult = true;
    }

    private void Rating_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (RankPreview is null || IlluminationWheel is null) return;
        var rank = RatingScale.Calculate(AllureWheel.Score, ImmersionWheel.Score, RationalityWheel.Score, IlluminationWheel.Score);
        var rated = (AllureWheel.Score.HasValue ? 1 : 0) + (ImmersionWheel.Score.HasValue ? 1 : 0)
            + (RationalityWheel.Score.HasValue ? 1 : 0) + (IlluminationWheel.Score.HasValue ? 1 : 0);
        var preview = rank is { } total ? $"{total:0.0} / {RatingScale.RankMaximum:0.0}"
            : rated > 0 ? $"已评 {rated}/4 项" : "未评分";
        if (RankPreview.Text == preview) return;
        RankPreview.Text = preview;
        UIElementAutomationPeer.FromElement(RankPreview)?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
    }

    private static void InitializeRating(RatingWheel wheel, int maximum, int? score)
    {
        wheel.Maximum = maximum;
        wheel.Value = score is >= RatingScale.Minimum && score <= maximum ? score.Value : 0;
    }

    private void Cancel_Click(object sender, RoutedEventArgs e) => DialogResult = false;
}
