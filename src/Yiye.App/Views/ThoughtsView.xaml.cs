using System.Windows;
using System.Windows.Controls;
using Yiye.Models;
using Yiye.Presentation;

namespace Yiye.Views;

public partial class ThoughtsView : UserControl
{
    private IReadOnlyList<MediaWork> _works = [];
    private IReadOnlyList<ThoughtSummary> _summaries = [];

    public event Action<string>? WorkRequested;
    public event Action? AddWorkRequested;
    public double ScrollOffset => ThoughtsScroll.VerticalOffset;

    public ThoughtsView() => InitializeComponent();

    public void RestoreScroll(double offset) => ThoughtsScroll.ScrollToVerticalOffset(offset);

    public void SetWorks(IEnumerable<MediaWork> works)
    {
        var selectedId = (WorkPicker.SelectedItem as MediaWork)?.Id;
        _works = works.OrderBy(work => work.Title, StringComparer.CurrentCultureIgnoreCase).ToList();
        WorkPicker.ItemsSource = _works;
        WorkPicker.SelectedItem = _works.FirstOrDefault(work => work.Id == selectedId);
        ExistingWorkPicker.Visibility = _works.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
        PickerEmptyText.Visibility = _works.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        ApplyFilter();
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
        CountText.Text = $"{filtered.Count} 部作品";
        var searching = search.Length > 0;
        EmptyTitle.Text = searching ? "没有找到相关作品" : "暂无思绪";
        EmptyDescription.Text = searching ? "试试其他作品名或作者。" : "选择作品，记录缘起或随记。";
        EmptyStartButton.Visibility = searching ? Visibility.Collapsed : Visibility.Visible;
        EmptyStartButton.Content = _works.Count == 0 ? "添加作品" : "选择作品";
    }

    private static bool Contains(string? text, string search) => text?.Contains(search, StringComparison.CurrentCultureIgnoreCase) == true;

    private void SearchBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (ThoughtList is null) return;
        ApplyFilter();
        ThoughtsScroll.ScrollToTop();
    }

    private void ChooseWork_Click(object sender, RoutedEventArgs e)
    {
        WorkPickerPanel.Visibility = Visibility.Visible;
        ThoughtsScroll.ScrollToTop();
        if (_works.Count > 0) WorkPicker.Focus();
    }

    private void ClosePicker_Click(object sender, RoutedEventArgs e)
    {
        WorkPickerPanel.Visibility = Visibility.Collapsed;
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

    private void EmptyStart_Click(object sender, RoutedEventArgs e)
    {
        if (_works.Count == 0) AddWorkRequested?.Invoke();
        else ChooseWork_Click(sender, e);
    }

    private void AddWork_Click(object sender, RoutedEventArgs e) => AddWorkRequested?.Invoke();
}
