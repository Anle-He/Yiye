using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Yiye.Models;
using Yiye.Presentation;

namespace Yiye.Views;

public partial class ThoughtsView : UserControl
{
    private IReadOnlyList<MediaWork> _works = [];
    private bool _pickerNeedsRefresh;
    private readonly ScrollViewer _scroll;

    public event Action<string>? WorkRequested;
    public event Action? SearchRequested;
    public string SearchText => SearchBox.Text.Trim();
    public double ScrollOffset => _scroll.VerticalOffset;

    public ThoughtsView()
    {
        InitializeComponent();
        ThoughtList.ApplyTemplate();
        _scroll = (ScrollViewer)ThoughtList.Template.FindName("ListScroll", ThoughtList);
    }

    public void RestoreScroll(double offset) => _scroll.ScrollToVerticalOffset(offset);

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

    public void Render(IReadOnlyList<ThoughtSummary> summaries)
    {
        // Keep measured rows and loaded covers when the next keystroke yields the same results.
        if (ThoughtList.ItemsSource is not ThoughtCard[] cards ||
            !cards.Select(card => card.Value).SequenceEqual(summaries))
            ThoughtList.ItemsSource = summaries.Select(summary => new ThoughtCard(summary)).ToArray();
        var empty = summaries.Count == 0;
        ThoughtList.Visibility = empty ? Visibility.Collapsed : Visibility.Visible;
        EmptyState.Visibility = empty ? Visibility.Visible : Visibility.Collapsed;
        SearchPanel.Visibility = empty && SearchText.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
        CountText.Text = empty ? string.Empty : $"{summaries.Count} 部作品";
        EmptyTitle.Text = SearchText.Length > 0 ? "没有找到匹配的思绪" : "暂无思绪";
    }

    private void SearchBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (ThoughtList is null) return;
        SearchClearButton.Visibility = string.IsNullOrEmpty(SearchBox.Text) ? Visibility.Collapsed : Visibility.Visible;
        SearchRequested?.Invoke();
        _scroll.ScrollToTop();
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
        _scroll.ScrollToTop();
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
