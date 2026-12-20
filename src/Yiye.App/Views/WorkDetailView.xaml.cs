using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Yiye.Models;
using Yiye.Operations;
using Yiye.Presentation;

namespace Yiye.Views;

public partial class WorkDetailView : UserControl
{
    private string? _renderedWorkId;
    private readonly CollectionContainer _olderPendingRecords = new();
    private readonly CollectionContainer _olderRecords = new();
    private readonly DispatcherTimer _loadingTimer;
    private ExperienceArchiveCard? _expandedRecord;
    private CoverChoice[] _coverChoices = [];
    private IReadOnlyList<TagSummary> _tagCatalog = [];
    private TagChoice[] _attached = [];
    private WorkTag? _sealTag;
    private WorkTag? SealTarget => WorkTagParent.SelectedParent is null && string.IsNullOrWhiteSpace(WorkTagInput.Text)
        ? _sealTag : null;
    private TagSeal? _newSeal;
    private bool _showingSeal;

    public MediaWork? Work { get; private set; }
    public ObservableCollection<ExperienceArchiveCard> CompletedExperiences { get; } = [];
    public ObservableCollection<ExperienceCard> UnfinishedExperiences { get; } = [];
    public event Action? CompletionRequested;
    public event Action<MediaExperience>? ExperienceRequested;
    public event Action? EditRequested;
    public event Action? DeleteRequested;
    public event Action? CoversRequested;
    public event Action<WorkCover>? PrimaryCoverRequested;
    public event Action? BackRequested;
    public event Action? ThoughtsRequested;
    public event Action<WorkTag>? TagRequested;
    public event Action<WorkTag>? TagRemovalRequested;
    public event Action<string, TagSeal?>? TagAdditionRequested;
    public event Action<WorkTag, TagSeal>? TagSealRequested;
    public FrameworkElement? CoverAnchor => DetailCovers.PrimaryCover;
    public ImageSource? CoverImageSource => DetailCovers.PrimaryImageSource;
    public bool IsCompact { get; private set; }
    public ScrollViewer DetailScroll { get; }
    public double ScrollOffset => DetailScroll.VerticalOffset;
    public void RestoreScroll(double offset) => DetailScroll.ScrollToVerticalOffset(offset);
    internal void FocusCompletionAction() => PrimaryExperienceButton.Focus();
    internal void ShowCompletionSaved()
    {
        if (Work is null) return;
        CompletionFeedback.Text = Work.Kind == "book" ? "阅读记录已保存" : "观看记录已保存";
        CompletionFeedbackBadge.Visibility = Visibility.Visible;
        UIElementAutomationPeer.CreatePeerForElement(CompletionFeedback)?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
    }
    internal void ClearCompletionFeedback()
    {
        CompletionFeedbackBadge.Visibility = Visibility.Collapsed;
        CompletionFeedback.Text = string.Empty;
    }
    public void SetReturnPath(string label, bool showThoughtsLink)
    {
        BackButton.Content = label;
        OpenThoughtsButton.Visibility = showThoughtsLink ? Visibility.Visible : Visibility.Collapsed;
    }
    public WorkDetailView()
    {
        InitializeComponent();
        DataContext = this;
        _loadingTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(120) };
        _loadingTimer.Tick += (_, _) =>
        {
            _loadingTimer.Stop();
            if (DetailBody.Visibility != Visibility.Visible)
                DetailEmpty.Visibility = Visibility.Visible;
        };
        HistoryList.Items.Clear();
        HistoryList.ItemsSource = new CompositeCollection { DetailHeader, _olderPendingRecords, CompletedHeader, _olderRecords };
        HistoryList.ApplyTemplate();
        DetailScroll = (ScrollViewer)HistoryList.Template.FindName("ListScroll", HistoryList);
    }
    public void Clear(bool preserveDisclosures = false, bool showLoading = false)
    {
        if (!preserveDisclosures) ResetDisclosures();
        ClearCompletionFeedback();
        _loadingTimer.Stop();
        Work = null;
        _sealTag = null;
        CloseTagEditor();
        LatestCompletedRecord.Content = LatestPendingRecord.Content = null;
        _olderPendingRecords.Collection = _olderRecords.Collection = null;
        CompletedExperiences.Clear();
        UnfinishedExperiences.Clear();
        DetailBody.Visibility = Visibility.Collapsed;
        DetailEmpty.Visibility = Visibility.Collapsed;
        if (showLoading) _loadingTimer.Start();
    }
    public void Render(WorkDetail detail, IReadOnlyList<TagSummary>? tagCatalog = null)
    {
        if (_renderedWorkId != detail.Work.Id) ResetDisclosures();
        _renderedWorkId = detail.Work.Id;
        RenderCovers(detail.Work, detail.Covers);
        RenderTags(detail.Work, tagCatalog ?? []);
        var work = new WorkCard(detail.Work);
        var allExperiences = detail.Experiences;
        DetailKickerText.Visibility = work.Kind == "screen" ? Visibility.Visible : Visibility.Collapsed;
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
        DetailRankValueText.Text = work.AggregateRankValueLabel;
        DetailScoreRing.Progress = RatingScale.GetPercentage(work.AggregateRank) ?? 0;
        AutomationProperties.SetName(DetailRankValueText, $"综合评分 {work.AggregateRankLabel}");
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
                IsExpanded = index > 0 && completed[index].Id == expandedRecordId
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

        _loadingTimer.Stop();
        DetailEmpty.Visibility = Visibility.Collapsed;
        DetailBody.Visibility = Visibility.Visible;
        if (IsVisible) DetailScoreRing.PlayEntrance();
    }
    public void RenderCovers(MediaWork work, IReadOnlyList<WorkCover> covers)
    {
        Work = work;
        DetailCovers.Render(work, covers);
        CoverViewport.ToolTip = covers.Count == 0 ? "点击添加封面" : "点击管理封面";
        // Keep thumbnail positions and focus when the repository moves the new primary to the front.
        if (_coverChoices.Length != covers.Count ||
            _coverChoices.Any(choice => !covers.Any(cover => cover.Id == choice.Cover.Id)))
        {
            _coverChoices = covers.Select((cover, index) => new CoverChoice(cover, index + 1)).ToArray();
            CoverChoices.ItemsSource = _coverChoices;
        }
        var primaryId = covers.FirstOrDefault()?.Id;
        foreach (var choice in _coverChoices)
            choice.IsPrimary = choice.Cover.Id == primaryId;

        ChangeCoverToggle.Visibility = covers.Count > 1 ? Visibility.Visible : Visibility.Collapsed;
        if (covers.Count < 2) ChangeCoverToggle.IsChecked = false;
    }

    public void RenderTags(MediaWork work, IReadOnlyList<TagSummary> catalog)
    {
        Work = work;
        _tagCatalog = catalog;
        _attached = work.Tags.Select(tag => new TagChoice(tag)).ToArray();
        AttachedTags.Collection = _attached;
        TagDivider.Visibility = work.Tags.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
        _sealTag = work.Tags.FirstOrDefault(tag => tag.Id == _sealTag?.Id) ?? work.Tags.FirstOrDefault();
        RefreshTagEditor();
    }

    internal void CloseTagEditor()
    {
        TagEditor.Visibility = Visibility.Collapsed;
        TagActionText.Text = "＋ 标签";
        AutomationProperties.SetName(AddTagButton, "添加或整理标签");
        _newSeal = null;
        WorkTagInput.Clear();
        foreach (var choice in _attached) choice.SetSelected(true);
    }

    private void AddTag_Click(object sender, RoutedEventArgs e)
    {
        if (TagEditor.Visibility == Visibility.Visible)
        {
            CloseTagEditor();
            return;
        }
        if (Work is null) return;
        WorkTagParent.SetChoices(_tagCatalog, Work.Kind);
        TagEditor.Visibility = Visibility.Visible;
        TagActionText.Text = "完成";
        AutomationProperties.SetName(AddTagButton, "完成标签整理");
        RefreshTagEditor();
        WorkTagInput.Focus();
    }

    private void TagEditor_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (TagEditor.Visibility != Visibility.Visible || WorkTagParent.IsDropDownOpen) return;
        if (e.Key == Key.Escape)
        {
            CloseTagEditor();
            AddTagButton.Focus();
        }
        else if (e.Key == Key.Enter && WorkTagInput.IsKeyboardFocusWithin) SubmitTag();
        else return;
        e.Handled = true;
    }

    private void TagInput_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(WorkTagInput.Text)) _newSeal = null;
        RefreshTagEditor();
    }

    private void TagParent_Changed(object sender, SelectionChangedEventArgs e) => RefreshTagEditor();

    private void RefreshTagEditor()
    {
        if (Work is not { } work) return;
        var target = SealTarget;
        var editing = TagEditor.Visibility == Visibility.Visible;
        foreach (var choice in _attached)
            choice.SetSelected(!editing || choice.Tag.Id == target?.Id);
        if (!editing) return;
        var parent = WorkTagParent.SelectedParent;
        var query = WorkTag.NormalizeName(WorkTagInput.Text);
        var tags = _tagCatalog.Select(item => item.Tag)
            .Where(tag => tag.Kind == work.Kind && (parent is null || tag.ParentId == parent.Id));
        string MatchName(WorkTag tag) => parent is null ? tag.Name : tag.Label;
        TagSuggestions.ItemsSource = tags
            .Where(tag => !work.Tags.Any(existing => existing.Id == tag.Id) &&
                MatchName(tag).Contains(query, StringComparison.CurrentCultureIgnoreCase))
            .Take(8).ToArray();

        if (query.Length > 0 && tags.Any(tag => string.Equals(MatchName(tag), query, StringComparison.OrdinalIgnoreCase)))
        {
            SealPicker.Visibility = Visibility.Collapsed;
            return;
        }
        SealPicker.Visibility = Visibility.Visible;
        SealPicker.SealTitle.Text = target is null ? "新标签印样" : $"「{target.Name}」印样";
        SealPicker.SealTitle.ToolTip = target is null ? "为新标签选一枚印" : $"更换后，所有使用「{target.Name}」的同类作品会一起更新";
        AutomationProperties.SetName(SealPicker, SealPicker.SealTitle.Text);
        var selected = target?.Seal ?? _newSeal ?? WorkTag.InitialSeal(query, work.Kind);
        _showingSeal = true;
        try
        {
            SealPicker.SelectedSeal = selected;
        }
        finally { _showingSeal = false; }
    }

    private void SealOption_Checked(object sender, RoutedEventArgs e)
    {
        if (_showingSeal || e.OriginalSource is not RadioButton { Tag: TagSeal seal }) return;
        if (SealTarget is not { } target) _newSeal = seal;
        else if (target.Seal != seal) TagSealRequested?.Invoke(target, seal);
    }

    private void SubmitTag_Click(object sender, RoutedEventArgs e) =>
        SubmitTag((sender as Button)?.Tag as WorkTag);

    private void SubmitTag(WorkTag? suggestion = null)
    {
        var name = suggestion?.Name ?? WorkTagParent.FullName(WorkTagInput.Text);
        if (name.Length > 0) TagAdditionRequested?.Invoke(name, suggestion is null ? _newSeal : null);
    }

    private void OpenTag_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: WorkTag tag }) return;
        if (TagEditor.Visibility != Visibility.Visible)
        {
            TagRequested?.Invoke(tag);
            return;
        }
        _sealTag = tag;
        WorkTagParent.SelectedIndex = 0;
        if (WorkTagInput.Text.Length > 0) WorkTagInput.Clear();
        else RefreshTagEditor();
        SealPicker.Children.OfType<RadioButton>().First(option => option.IsChecked == true).Focus();
    }

    private void RemoveTag_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: WorkTag tag }) TagRemovalRequested?.Invoke(tag);
    }
    private void CoverChoice_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: CoverChoice { IsPrimary: false } choice })
            PrimaryCoverRequested?.Invoke(choice.Cover);
    }
    private void DetailHeader_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Escape || ChangeCoverToggle.IsChecked != true ||
            (!CoverPickerPanel.IsKeyboardFocusWithin && !ChangeCoverToggle.IsKeyboardFocusWithin)) return;

        ChangeCoverToggle.IsChecked = false;
        ChangeCoverToggle.Focus();
        e.Handled = true;
    }
    private void Back_Click(object sender, RoutedEventArgs e) => BackRequested?.Invoke();
    private void Thoughts_Click(object sender, RoutedEventArgs e) => ThoughtsRequested?.Invoke();
    private void Detail_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        IsCompact = PageLayout.IsCompact(e.NewSize);
        var compact = IsCompact;
        DetailBody.Padding = compact ? new Thickness(16) : new Thickness(22, 20, 22, 20);
        CoverViewport.Width = compact ? 92 : 120;
        CoverViewport.Height = compact ? 128 : 165;
        DetailTitleText.FontSize = compact ? 28 : 30;
        DetailTitleText.LineHeight = compact ? 32 : 34;
        DetailBody.Margin = compact ? new Thickness(20, 10, 20, 8) : new Thickness(24, 10, 24, 16);
    }
    private void ResetDisclosures()
    {
        _renderedWorkId = null;
        _expandedRecord = null;
        ChangeCoverToggle.IsChecked = false;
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
        if (_expandedRecord is { } record)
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
    private void PrimaryExperience_Click(object sender, RoutedEventArgs e)
    {
        ClearCompletionFeedback();
        CompletionRequested?.Invoke();
    }
    private void EditWork_Click(object sender, RoutedEventArgs e) => EditRequested?.Invoke();
    private void DeleteWork_Click(object sender, RoutedEventArgs e) => DeleteRequested?.Invoke();
    private void ManageCovers_Click(object sender, RoutedEventArgs e) => CoversRequested?.Invoke();
    private void DetailCovers_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (Work is null) return;
        CoversRequested?.Invoke();
        e.Handled = true;
    }
    private void EditExperience_Click(object sender, RoutedEventArgs e)
    {
        var experience = (sender as FrameworkElement)?.Tag switch { MediaExperience value => value, ExperienceCard card => card.Value, _ => null };
        if (experience is null) return;
        ClearCompletionFeedback();
        ExperienceRequested?.Invoke(experience);
    }

    private sealed class CoverChoice(WorkCover cover, int number) : INotifyPropertyChanged
    {
        private bool _isPrimary;
        public WorkCover Cover { get; } = cover;
        public string AutomationName => $"封面 {number}（{(IsPrimary ? "主封面" : "设为主封面")}）";
        public bool IsPrimary
        {
            get => _isPrimary;
            set
            {
                if (_isPrimary == value) return;
                _isPrimary = value;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsPrimary)));
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(AutomationName)));
            }
        }
        public event PropertyChangedEventHandler? PropertyChanged;
    }
}
