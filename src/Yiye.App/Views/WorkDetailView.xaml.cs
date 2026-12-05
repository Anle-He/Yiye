using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Controls;
using Yiye.Operations;
using Yiye.Models;
using Yiye.Presentation;
using System.Windows.Media;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
namespace Yiye.Views;

public partial class WorkDetailView : UserControl
{
    private string? _renderedWorkId;
    private readonly CollectionContainer _olderPendingRecords = new();
    private readonly CollectionContainer _olderRecords = new();
    private ExperienceArchiveCard? _expandedRecord;

    public MediaWork? Work { get; private set; }
    public ObservableCollection<ExperienceArchiveCard> CompletedExperiences { get; } = [];
    public ObservableCollection<ExperienceCard> UnfinishedExperiences { get; } = [];
    public event Action? CompletionRequested;
    public event Action<MediaExperience>? ExperienceRequested;
    public event Action? EditRequested;
    public event Action? DeleteRequested;
    public event Action? CoversRequested;
    public event Action? BackRequested;
    public event Action? ThoughtsRequested;
    public FrameworkElement? CoverAnchor => DetailCovers.PrimaryCover;
    public ImageSource? CoverImageSource => DetailCovers.PrimaryImageSource;
    public bool IsCompact { get; private set; }
    public ScrollViewer DetailScroll { get; }
    public double ScrollOffset => DetailScroll.VerticalOffset;
    public void RestoreScroll(double offset) => DetailScroll.ScrollToVerticalOffset(offset);
    public void SetReturnPath(string label, bool showThoughtsLink)
    {
        BackButton.Content = label;
        OpenThoughtsButton.Visibility = showThoughtsLink ? Visibility.Visible : Visibility.Collapsed;
    }
    public WorkDetailView()
    {
        InitializeComponent();
        DataContext = this;
        HistoryList.Items.Clear();
        HistoryList.ItemsSource = new CompositeCollection { DetailHeader, _olderPendingRecords, CompletedHeader, _olderRecords };
        HistoryList.ApplyTemplate();
        DetailScroll = (ScrollViewer)HistoryList.Template.FindName("DetailScroll", HistoryList);
    }
    public void Clear(bool preserveDisclosures = false)
    {
        if (!preserveDisclosures) ResetDisclosures();
        Work = null;
        LatestCompletedRecord.Content = LatestPendingRecord.Content = null;
        _olderPendingRecords.Collection = _olderRecords.Collection = null;
        CompletedExperiences.Clear();
        UnfinishedExperiences.Clear();
        DetailBody.Visibility = Visibility.Collapsed;
        DetailEmpty.Visibility = Visibility.Visible;
    }
    public void Render(WorkDetail detail)
    {
        if (_renderedWorkId != detail.Work.Id) ResetDisclosures();
        _renderedWorkId = detail.Work.Id;
        Work = detail.Work;
        var work = new WorkCard(detail.Work);
        var allExperiences = detail.Experiences;
        DetailCovers.Render(detail.Work, detail.Covers);
        DetailKickerText.Text = work.Kind == "book" ? "书籍" : "影视";
        DetailTitleText.Text = work.Title;
        DetailSubtitleText.Text = work.Subtitle ?? string.Empty;
        DetailSubtitleText.Visibility = string.IsNullOrWhiteSpace(work.Subtitle)
            ? Visibility.Collapsed
            : Visibility.Visible;
        DetailAuthorText.Text = work.Author ?? string.Empty;
        DetailAuthorText.Visibility = work.Kind == "book" && !string.IsNullOrWhiteSpace(work.Author)
            ? Visibility.Visible
            : Visibility.Collapsed;
        SummarySurface.Visibility = work.HasAggregateRank ? Visibility.Visible : Visibility.Collapsed;
        DetailRankValueRun.Text = work.AggregateRankValueLabel;
        DetailRankMaximumRun.Text = work.HasAggregateRank ? $" {work.AggregateRankMaximumLabel}" : string.Empty;
        PrimaryExperienceButton.Content = work.Kind == "book" ? "记一次阅读" : "记一次观看";
        HistoryTitle.Text = work.Kind == "book" ? "阅读记录" : "观看记录";

        UnfinishedExperiences.Clear();
        foreach (var experience in allExperiences.Where(experience => experience.CompletedOn is null)
                     .OrderByDescending(experience => experience.UpdatedAt).ThenByDescending(experience => experience.CreatedAt))
            UnfinishedExperiences.Add(new ExperienceCard(experience));
        LatestPendingRecord.Content = UnfinishedExperiences.FirstOrDefault();
        UnfinishedHistory.Visibility = UnfinishedExperiences.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        PendingRecordsDisclosure.Header = $"全部待完成记录（{UnfinishedExperiences.Count}）";
        PendingRecordsDisclosure.Visibility = UnfinishedExperiences.Count > 1 ? Visibility.Visible : Visibility.Collapsed;
        if (UnfinishedExperiences.Count < 2) PendingRecordsDisclosure.IsExpanded = false;
        _olderPendingRecords.Collection = PendingRecordsDisclosure.IsExpanded
            ? UnfinishedExperiences.Skip(1).ToArray()
            : null;

        var expandedRecordId = _expandedRecord?.Experience.Id;
        _expandedRecord = null;
        _olderRecords.Collection = null;
        CompletedExperiences.Clear();
        var completed = allExperiences.Where(experience => experience.CompletedOn is not null)
            .OrderByDescending(experience => experience.CompletedOn).ThenByDescending(experience => experience.CreatedAt).ToList();
        for (var index = 0; index < completed.Count; index++)
        {
            var card = new ExperienceArchiveCard
            {
                Experience = completed[index],
                ArchiveNumber = completed.Count - index,
                LatestLabel = index == 0 ? (work.Kind == "book" ? "最近读完" : "最近看完") : null,
                IsExpanded = completed[index].Id == expandedRecordId
            };
            if (card.IsExpanded) _expandedRecord = card;
            CompletedExperiences.Add(card);
        }
        LatestCompletedRecord.Content = CompletedExperiences.FirstOrDefault();
        LatestCompletedRecord.Visibility = completed.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
        AllHistoryToggle.Content = $"全部记录（{completed.Count}）";
        AllHistoryToggle.Visibility = completed.Count > 1 ? Visibility.Visible : Visibility.Collapsed;
        if (completed.Count < 2) AllHistoryToggle.IsChecked = false;
        else if (AllHistoryToggle.IsChecked == true) ShowOlderRecords();
        HistoryEmpty.Visibility = completed.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

        DetailEmpty.Visibility = Visibility.Collapsed;
        DetailBody.Visibility = Visibility.Visible;
    }
    private void Back_Click(object sender, RoutedEventArgs e) => BackRequested?.Invoke();
    private void Thoughts_Click(object sender, RoutedEventArgs e) => ThoughtsRequested?.Invoke();
    private void Detail_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        IsCompact = e.NewSize.Width < 900;
        var compact = IsCompact;
        DetailBody.Padding = compact ? new Thickness(16) : new Thickness(22, 20, 22, 20);
        CoverViewport.Width = compact ? 92 : 120;
        CoverViewport.Height = compact ? 128 : 165;
        DetailTitleText.FontSize = compact ? 22 : 24;
        DetailTitleText.LineHeight = compact ? 30 : 32;
        DetailBody.Margin = compact ? new Thickness(20, 10, 20, 8) : new Thickness(24, 16, 24, 16);
    }
    private void ResetDisclosures()
    {
        _renderedWorkId = null;
        _expandedRecord = null;
        AllHistoryToggle.IsChecked = false;
        PendingRecordsDisclosure.IsExpanded = false;
    }
    private void Archive_Expanded(object sender, RoutedEventArgs e)
    {
        if (sender is not Expander disclosure || e.Source != disclosure || disclosure.DataContext is not ExperienceArchiveCard card)
            return;
        var previous = _expandedRecord;
        _expandedRecord = card;
        if (previous is not null && previous != card) previous.IsExpanded = false;
    }
    private void Archive_Collapsed(object sender, RoutedEventArgs e)
    {
        if (e.Source != sender || sender is not Expander { DataContext: ExperienceArchiveCard card } ||
            !ReferenceEquals(card, _expandedRecord)) return;
        _expandedRecord = null;
    }
    private void ShowOlderRecords() => _olderRecords.Collection = CompletedExperiences.Skip(1).ToArray();
    private void PendingRecords_Expanded(object sender, RoutedEventArgs e) =>
        _olderPendingRecords.Collection = UnfinishedExperiences.Skip(1).ToArray();
    private void PendingRecords_Collapsed(object sender, RoutedEventArgs e) => _olderPendingRecords.Collection = null;
    private void AllHistory_Checked(object sender, RoutedEventArgs e) => ShowOlderRecords();
    private void AllHistory_Unchecked(object sender, RoutedEventArgs e)
    {
        if (_expandedRecord is { } record && !ReferenceEquals(record, LatestCompletedRecord.Content))
        {
            _expandedRecord = null;
            record.IsExpanded = false;
        }
        _olderRecords.Collection = null;
    }
    private void WorkMenu_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { ContextMenu: { } menu } button) return;
        menu.PlacementTarget = button;
        menu.Placement = PlacementMode.Bottom;
        menu.IsOpen = true;
    }
    private void PrimaryExperience_Click(object sender, RoutedEventArgs e) => CompletionRequested?.Invoke();
    private void EditWork_Click(object sender, RoutedEventArgs e) => EditRequested?.Invoke();
    private void DeleteWork_Click(object sender, RoutedEventArgs e) => DeleteRequested?.Invoke();
    private void ManageCovers_Click(object sender, RoutedEventArgs e) => CoversRequested?.Invoke();
    private void EditExperience_Click(object sender, RoutedEventArgs e)
    {
        var experience = (sender as FrameworkElement)?.Tag switch { MediaExperience value => value, ExperienceCard card => card.Value, _ => null };
        if (experience is not null) ExperienceRequested?.Invoke(experience);
    }
}
