using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Yiye.Models;

namespace Yiye;

public partial class ThoughtNoteWindow : Window
{
    private readonly string _workId;
    private readonly ThoughtNote? _existing;
    private readonly bool _canDelete;
    private bool _dateValidationFailed;

    public ThoughtNote? Note { get; private set; }
    public bool DeleteRequested { get; private set; }

    public ThoughtNoteWindow(string workId, ThoughtNote? existing = null, bool editing = true)
    {
        _workId = workId;
        _existing = existing;
        _canDelete = existing is not null && editing;
        InitializeComponent();
        LoggedOnPicker.SelectedDate = (existing?.LoggedOn ?? DateOnly.FromDateTime(DateTime.Today)).ToDateTime(TimeOnly.MinValue);
        if (existing is not null)
        {
            if (_canDelete) { Title = "编辑随记"; HeadingText.Text = "编辑随记"; }
            ContentBox.Text = existing.Content;
            LocationBox.Text = existing.Location ?? string.Empty;
            DeleteButton.Visibility = _canDelete ? Visibility.Visible : Visibility.Collapsed;
        }
        Loaded += (_, _) =>
        {
            ContentBox.Focus();
            ContentBox.CaretIndex = ContentBox.Text.Length;
        };
    }

    private void ContentBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (SaveButton is null) return;
        SaveButton.IsEnabled = !string.IsNullOrWhiteSpace(ContentBox.Text);
        if (SaveButton.IsEnabled && !_dateValidationFailed) ValidationText.Visibility = Visibility.Collapsed;
    }

    private void LoggedOnPicker_DateValidationError(object? sender, DatePickerDateValidationErrorEventArgs e)
    {
        e.ThrowException = false;
        _dateValidationFailed = true;
        ShowValidation("日期格式不正确，请重新输入或从日历选择。");
    }

    private void LoggedOnPicker_SelectedDateChanged(object? sender, SelectionChangedEventArgs e)
    {
        _dateValidationFailed = false;
        if (ValidationText is not null) ValidationText.Visibility = Visibility.Collapsed;
    }

    private void Save_Click(object sender, RoutedEventArgs e) => Save();

    private void Save()
    {
        var content = ContentBox.Text;
        if (string.IsNullOrWhiteSpace(content))
        {
            ShowValidation("写下一点想法，再保存。");
            ContentBox.Focus();
            return;
        }
        if (_dateValidationFailed)
        {
            ShowValidation("日期格式不正确，请重新输入或从日历选择。");
            _dateValidationFailed = false;
            LoggedOnPicker.Focus();
            return;
        }
        var dateText = LoggedOnPicker.Text;
        var loggedOn = DateTime.Today;
        if (!string.IsNullOrWhiteSpace(dateText) && !DateTime.TryParse(dateText, CultureInfo.CurrentCulture, DateTimeStyles.None, out loggedOn))
        {
            ShowValidation("日期格式不正确，请重新输入或从日历选择。");
            LoggedOnPicker.Focus();
            return;
        }
        var now = DateTimeOffset.Now;
        Note = new ThoughtNote
        {
            Id = _existing?.Id ?? Guid.NewGuid().ToString("N"),
            WorkId = _workId,
            Content = content,
            Location = string.IsNullOrWhiteSpace(LocationBox.Text) ? null : LocationBox.Text.Trim(),
            LoggedOn = DateOnly.FromDateTime(loggedOn),
            CreatedAt = _existing?.CreatedAt ?? now,
            UpdatedAt = now
        };
        DialogResult = true;
    }

    private void ShowValidation(string message)
    {
        if (ValidationText is null) return;
        ValidationText.Text = message;
        ValidationText.Visibility = Visibility.Visible;
    }

    private void Delete_Click(object sender, RoutedEventArgs e)
    {
        if (!_canDelete) return;
        var result = MessageBox.Show(this, "删除这则随记？删除后无法恢复。", "删除随记", MessageBoxButton.YesNo,
            MessageBoxImage.Warning, MessageBoxResult.No);
        if (result != MessageBoxResult.Yes) return;
        DeleteRequested = true;
        DialogResult = true;
    }

    private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter || Keyboard.Modifiers != ModifierKeys.Control) return;
        e.Handled = true;
        Save();
    }

    private void Cancel_Click(object sender, RoutedEventArgs e) => DialogResult = false;
}
