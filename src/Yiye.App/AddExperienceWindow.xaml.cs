using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using Yiye.Models;
using Yiye.Presentation;

namespace Yiye;

public partial class AddExperienceWindow : Window
{
    private readonly string _workId;
    private readonly string _kind;
    private readonly MediaExperience? _existing;

    public AddExperienceWindow(string workId, string kind, MediaExperience? existing = null, IReadOnlyList<HistoricalProgressEntry>? progress = null)
    {
        _workId = workId;
        _kind = kind;
        _existing = existing;
        InitializeComponent();
        Loaded += (_, _) =>
        {
            var area = SystemParameters.WorkArea;
            Width = Math.Min(920, Math.Max(MinWidth, (Owner?.ActualWidth ?? area.Width) - 40));
            Height = Math.Min(650, Math.Max(MinHeight, (Owner?.ActualHeight ?? area.Height) - 40));
            MaxWidth = Math.Max(MinWidth, area.Width);
            MaxHeight = Math.Max(MinHeight, area.Height);
        };
        var editingCompleted = existing?.CompletedOn is not null;
        Title = editingCompleted
            ? (kind == "book" ? "编辑本次阅读" : "编辑本次观看")
            : (kind == "book" ? "记一次阅读" : "记一次观看");
        EndDateLabel.Text = kind == "book" ? "读完日期" : "看完日期";
        PopulateRatingBox(AllureBox, RatingScale.AllureMaximum);
        foreach (var box in new[] { ImmersionBox, RationalityBox, IlluminationBox })
        {
            PopulateRatingBox(box, RatingScale.DimensionMaximum);
        }
        CompletedOnPicker.SelectedDate = existing?.CompletedOn?.ToDateTime(TimeOnly.MinValue) ?? DateTime.Today;
        NotesBox.Text = existing?.Notes ?? string.Empty;
        SetRating(AllureBox, existing?.Allure);
        SetRating(ImmersionBox, existing?.Immersion);
        SetRating(RationalityBox, existing?.Rationality);
        SetRating(IlluminationBox, existing?.Illumination);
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
        var wide = e.NewSize.Width >= 760;
        CompletionPanel.ColumnDefinitions[1].Width = new GridLength(wide ? 32 : 0);
        CompletionPanel.ColumnDefinitions[2].Width = wide ? new GridLength(1.1, GridUnitType.Star) : new GridLength(0);
        Grid.SetColumn(RatingSection, wide ? 2 : 0);
        Grid.SetRow(RatingSection, wide ? 0 : 1);
        Grid.SetRowSpan(RatingSection, wide ? 3 : 1);
        Grid.SetRow(NotesSection, wide ? 1 : 2);
        Grid.SetRow(HistoricalProgressPanel, wide ? 2 : 3);
        RatingSection.Margin = wide ? new Thickness() : new Thickness(0, 24, 0, 0);
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        DateOnly? startedOn = _existing?.StartedOn;
        DateOnly? completedOn = CompletedOnPicker.SelectedDate is null
            ? null
            : DateOnly.FromDateTime(CompletedOnPicker.SelectedDate.Value);
        if (completedOn is null)
        {
            DateError.Text = $"请选择{EndDateLabel.Text}";
            DateError.Visibility = Visibility.Visible;
            CompletedOnPicker.Focus();
            return;
        }
        if (startedOn is not null && completedOn is not null && completedOn < startedOn)
        {
            DateError.Text = $"{EndDateLabel.Text}不能早于开始日期";
            DateError.Visibility = Visibility.Visible;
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
            Allure = GetRating(AllureBox),
            Immersion = GetRating(ImmersionBox),
            Rationality = GetRating(RationalityBox),
            Illumination = GetRating(IlluminationBox),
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

    private void Rating_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (RankPreview is null)
        {
            return;
        }
        var rank = RatingScale.Calculate(GetRating(AllureBox), GetRating(ImmersionBox), GetRating(RationalityBox), GetRating(IlluminationBox));
        RankPreview.Text = rank is null ? string.Empty : $"{rank:0.0} / {RatingScale.RankMaximum:0.0}";
    }

    private static void RatingBox_Loaded(object sender, RoutedEventArgs e)
    {
        if (sender is not ComboBox box) return;
        box.ApplyTemplate();
        if (box.Template.FindName("ToggleButton", box) is ToggleButton toggle)
        {
            // Finish the opening click before the popup can receive a mouse release.
            toggle.ClickMode = ClickMode.Release;
        }
    }

    private static void PopulateRatingBox(ComboBox box, int maximum)
    {
        box.Loaded += RatingBox_Loaded;
        var emptyOption = new ComboBoxItem { Content = "—" };
        AutomationProperties.SetName(emptyOption, "未评分");
        box.Items.Add(emptyOption);
        for (var score = RatingScale.Minimum; score <= maximum; score++)
        {
            box.Items.Add(new ComboBoxItem { Content = score.ToString(), Tag = score.ToString() });
        }
        box.SelectedIndex = 0;
    }

    private static int? GetRating(ComboBox box) =>
        box.SelectedItem is ComboBoxItem item && int.TryParse(item.Tag?.ToString(), out var score) ? score : null;

    private static void SetRating(ComboBox box, int? score) => box.SelectedIndex = score ?? 0;

    private void Cancel_Click(object sender, RoutedEventArgs e) => DialogResult = false;
}
