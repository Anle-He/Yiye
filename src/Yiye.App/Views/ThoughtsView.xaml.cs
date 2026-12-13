using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Yiye.Models;
using Yiye.Presentation;

namespace Yiye.Views;

public partial class ThoughtsView : UserControl
{
    private IReadOnlyList<MediaWork> _works = [];
    private IReadOnlyList<ThoughtSummary> _summaries = [];
    private bool _pickerNeedsRefresh;

    public event Action<string>? WorkRequested;
    public double ScrollOffset => ThoughtsScroll.VerticalOffset;

    public ThoughtsView() => InitializeComponent();

    public void RestoreScroll(double offset) => ThoughtsScroll.ScrollToVerticalOffset(offset);

    public bool FocusSearch()
    {
        if (SearchPanel.Visibility != Visibility.Visible) return false;
        SearchBox.Focus();
        SearchBox.SelectAll();
        return true;
    }

    public void SetWorks(IReadOnlyList<MediaWork> works)
    {
        _works = works;
        _pickerNeedsRefresh = true;
        if (_works.Count == 0) WorkPickerPanel.Visibility = Visibility.Collapsed;
        if (WorkPickerPanel.Visibility == Visibility.Visible) RefreshPicker();
        ChooseWorkButton.Visibility = _works.Count > 0 && WorkPickerPanel.Visibility != Visibility.Visible
            ? Visibility.Visible : Visibility.Collapsed;
    }

    // The title-sorted picker is optional. Defer sorting until the user opens it.
    private void RefreshPicker()
    {
        if (!_pickerNeedsRefresh) return;
        var selectedId = (WorkPicker.SelectedItem as MediaWork)?.Id;
        WorkPicker.ItemsSource = _works.OrderBy(work => work.Title, StringComparer.CurrentCultureIgnoreCase).ToArray();
        WorkPicker.SelectedItem = selectedId is null ? null : _works.FirstOrDefault(work => work.Id == selectedId);
        _pickerNeedsRefresh = false;
    }

    public void Render(IEnumerable<ThoughtSummary> summaries)
    {
        _summaries = summaries.OrderByDescending(summary => summary.UpdatedAt).ThenBy(summary => summary.Work.Title).ToList();
        if (_summaries.Count == 0) SearchBox.Clear();
        ApplyFilter();
    }

    private void ApplyFilter()
    {
        var search = SearchBox.Text.Trim();
        var filtered = _summaries.Where(summary => search.Length == 0
            || Contains(summary.Work.Title, search)
            || Contains(summary.Work.Author, search)
            || Contains(summary.Origin, search)
            || Contains(summary.LatestNote, search)).Select(summary => new ThoughtCard(summary)).ToList();
        ThoughtList.ItemsSource = filtered;
        ThoughtList.Visibility = filtered.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
        EmptyState.Visibility = filtered.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        SearchPanel.Visibility = _summaries.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
        CountText.Text = filtered.Count == 0 ? string.Empty : $"{filtered.Count} 部作品";
        EmptyTitle.Text = search.Length > 0 ? "没有找到匹配的思绪" : "暂无思绪";
    }

    private static bool Contains(string? text, string search) => text?.Contains(search, StringComparison.CurrentCultureIgnoreCase) == true;

    private void SearchBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (ThoughtList is null) return;
        SearchClearButton.Visibility = string.IsNullOrEmpty(SearchBox.Text) ? Visibility.Collapsed : Visibility.Visible;
        ApplyFilter();
        ThoughtsScroll.ScrollToTop();
    }

    private void SearchBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Escape || string.IsNullOrEmpty(SearchBox.Text)) return;
        SearchBox.Clear();
        e.Handled = true;
    }

    private void SearchClear_Click(object sender, RoutedEventArgs e)
    {
        SearchBox.Clear();
        SearchBox.Focus();
    }

    private void ChooseWork_Click(object sender, RoutedEventArgs e)
    {
        RefreshPicker();
        WorkPickerPanel.Visibility = Visibility.Visible;
        ChooseWorkButton.Visibility = Visibility.Collapsed;
        ThoughtsScroll.ScrollToTop();
        WorkPicker.Focus();
    }

    private void ClosePicker_Click(object sender, RoutedEventArgs e)
    {
        WorkPickerPanel.Visibility = Visibility.Collapsed;
        ChooseWorkButton.Visibility = Visibility.Visible;
        ChooseWorkButton.Focus();
    }

    private void WorkPicker_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (OpenPickedWorkButton is not null) OpenPickedWorkButton.IsEnabled = WorkPicker.SelectedItem is MediaWork;
    }

    private void OpenPickedWork_Click(object sender, RoutedEventArgs e)
    {
        if (WorkPicker.SelectedItem is MediaWork work) WorkRequested?.Invoke(work.Id);
    }

    private void OpenThought_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is string id) WorkRequested?.Invoke(id);
    }
}
