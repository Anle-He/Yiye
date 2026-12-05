using System.Windows;
using System.Windows.Controls;
using Yiye.Models;
using Yiye.Presentation;

namespace Yiye.Views;

public partial class WorkThoughtsView : UserControl
{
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
        Clear();
    }

    public void RestoreScroll(double offset) => DetailScroll.ScrollToVerticalOffset(offset);
    public void SetReturnPath(bool returnToWork)
    {
        BackButton.Content = returnToWork ? "返回作品" : "返回思绪";
        WorkDetailButton.Visibility = returnToWork ? Visibility.Collapsed : Visibility.Visible;
    }

    public void Clear()
    {
        Work = null;
        WorkCover.DataContext = null;
        NoteList.ItemsSource = null;
        WorkActions.Visibility = Visibility.Collapsed;
        DetailScroll.Visibility = Visibility.Collapsed;
        DetailEmpty.Visibility = Visibility.Visible;
    }

    public void Render(WorkThoughts thoughts)
    {
        Work = thoughts.Work;
        WorkCover.DataContext = thoughts.Work;
        KindGlyph.Text = thoughts.Work.Kind == "book" ? "书" : "影";
        WorkTitle.Text = thoughts.Work.Title;
        WorkAuthor.Text = thoughts.Work.Author ?? string.Empty;
        WorkAuthor.Visibility = string.IsNullOrWhiteSpace(thoughts.Work.Author) ? Visibility.Collapsed : Visibility.Visible;
        var hasOrigin = !string.IsNullOrWhiteSpace(thoughts.Origin);
        OriginText.Text = thoughts.Origin;
        OriginHeading.Visibility = OriginText.Visibility = hasOrigin ? Visibility.Visible : Visibility.Collapsed;
        EditOriginButton.Content = hasOrigin ? "编辑缘起" : "写下缘起";
        var notes = thoughts.Notes.OrderByDescending(note => note.LoggedOn).ThenByDescending(note => note.CreatedAt)
            .Select(note => new ThoughtNoteCard(note)).ToList();
        NoteList.ItemsSource = notes;
        NotesHeader.Visibility = NoteList.Visibility = notes.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
        NotesEmpty.Visibility = notes.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        NoteCountText.Text = notes.Count == 0 ? string.Empty : $"{notes.Count} 则";
        WorkActions.Visibility = Visibility.Visible;
        DetailEmpty.Visibility = Visibility.Collapsed;
        DetailScroll.Visibility = Visibility.Visible;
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
