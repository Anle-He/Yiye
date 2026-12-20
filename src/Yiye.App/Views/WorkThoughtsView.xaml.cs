using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Threading;
using Yiye.Models;
using Yiye.Presentation;

namespace Yiye.Views;

public partial class WorkThoughtsView : UserControl
{
    private readonly DispatcherTimer _loadingTimer;
    private readonly CollectionContainer _notes = new();
    public ScrollViewer DetailScroll { get; }
    public MediaWork? Work { get; private set; }
    public event Action? BackRequested;
    public event Action? WorkRequested;
    public event Action? OriginRequested;
    public event Action? AddNoteRequested;
    public event Action? ExportRequested;
    public event Action<ThoughtNote>? EditNoteRequested;
    public double ScrollOffset => DetailScroll.VerticalOffset;

    public WorkThoughtsView()
    {
        InitializeComponent();
        NoteList.Items.Clear();
        NoteList.ItemsSource = new CompositeCollection { ThreadHeader, _notes };
        NoteList.ApplyTemplate();
        DetailScroll = (ScrollViewer)NoteList.Template.FindName("ListScroll", NoteList);
        _loadingTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(120) };
        _loadingTimer.Tick += (_, _) =>
        {
            _loadingTimer.Stop();
            if (NoteList.Visibility != Visibility.Visible)
                DetailEmpty.Visibility = Visibility.Visible;
        };
        Clear();
    }

    public void RestoreScroll(double offset) => DetailScroll.ScrollToVerticalOffset(offset);
    public void SetReturnPath(bool returnToWork)
    {
        BackButton.Content = returnToWork ? "返回作品" : "返回思绪";
        WorkDetailButton.Visibility = returnToWork ? Visibility.Collapsed : Visibility.Visible;
    }

    public void Clear(bool showLoading = false)
    {
        _loadingTimer.Stop();
        // Measure the header before restoring a pixel offset into variable-height notes.
        DetailScroll.ScrollToTop();
        Work = null;
        WorkCover.DataContext = null;
        _notes.Collection = null;
        WorkActions.Visibility = Visibility.Collapsed;
        NoteList.Visibility = Visibility.Collapsed;
        DetailEmpty.Visibility = Visibility.Collapsed;
        if (showLoading) _loadingTimer.Start();
    }

    internal void SetWork(MediaWork work)
    {
        Work = work;
        WorkCover.DataContext = work;
        var isScreen = work.Kind == "screen";
        CoverPlaceholder.Background = (System.Windows.Media.Brush)FindResource(isScreen ? "ScreenPlaceholderBrush" : "BookPlaceholderBrush");
        KindIcon.Template = (ControlTemplate)FindResource(isScreen ? "YiyeScreenGlyph" : "YiyeBookGlyph");
        KindIcon.Foreground = (System.Windows.Media.Brush)FindResource(isScreen ? "ScreenAccentBrush" : "AccentStrongBrush");
        WorkTitle.Text = work.Title;
        WorkAuthor.Text = work.Author ?? string.Empty;
        WorkAuthor.Visibility = string.IsNullOrWhiteSpace(work.Author) ? Visibility.Collapsed : Visibility.Visible;
    }

    public void Render(WorkThoughts thoughts)
    {
        _loadingTimer.Stop();
        SetWork(thoughts.Work);
        var hasOrigin = !string.IsNullOrWhiteSpace(thoughts.Origin);
        OriginText.Text = thoughts.Origin;
        OriginHeading.Visibility = OriginText.Visibility = hasOrigin ? Visibility.Visible : Visibility.Collapsed;
        EditOriginButton.Content = hasOrigin ? "编辑缘起" : "写下缘起";
        var notes = thoughts.Notes.Reverse().Select(note => new ThoughtNoteCard(note)).ToList();
        _notes.Collection = notes;
        NotesHeader.Visibility = notes.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
        NotesEmpty.Visibility = notes.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        NoteCountText.Text = notes.Count == 0 ? string.Empty : $"{notes.Count} 则";
        WorkActions.Visibility = Visibility.Visible;
        DetailEmpty.Visibility = Visibility.Collapsed;
        NoteList.Visibility = Visibility.Visible;
    }

    private void Back_Click(object sender, RoutedEventArgs e) => BackRequested?.Invoke();
    private void Work_Click(object sender, RoutedEventArgs e) => WorkRequested?.Invoke();
    private void Origin_Click(object sender, RoutedEventArgs e) => OriginRequested?.Invoke();
    private void AddNote_Click(object sender, RoutedEventArgs e) => AddNoteRequested?.Invoke();
    private void Export_Click(object sender, RoutedEventArgs e) => ExportRequested?.Invoke();

    private void EditNote_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is ThoughtNote note) EditNoteRequested?.Invoke(note);
    }
}
