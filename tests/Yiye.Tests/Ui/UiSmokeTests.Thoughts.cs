using System.Runtime.ExceptionServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Yiye.Models;
using Yiye.Operations;
using Yiye.Presentation;

namespace Yiye.Tests;

public sealed partial class UiSmokeTests
{
    private static void AssertThoughtsFlow(TempDatabase context)
    {
        var library = new LibraryApplication(context.Database);
        var work = new MediaWork { Title = "思绪交互检查", Kind = "book" };
        library.AddWorkAsync(work).GetAwaiter().GetResult();
        library.SaveOriginAsync(work.Id, "想知道故事怎样展开。").GetAwaiter().GetResult();
        var note = new ThoughtNote { WorkId = work.Id, Content = "  第一行\r\n第二行  " };
        library.SaveThoughtNoteAsync(note, editing: false).GetAwaiter().GetResult();
        var window = new MainWindow(library);
        try
        {
            window.InitializeLibraryAsync().GetAwaiter().GetResult();
            window.Show();
            window.ShowThoughtsAsync().GetAwaiter().GetResult();
            AssertSharedShell(window, "ThoughtsButton");
            var list = (ListBox)window.ThoughtsView.FindName("ThoughtList");
            Assert.Single(list.Items);
            window.UpdateLayout();
            SaveSnapshot(window, "thoughts-index.png");
            var originalCard = list.Items[0];
            var search = (TextBox)window.ThoughtsView.FindName("SearchBox");
            search.Text = "第二行";
            Assert.Same(originalCard, list.Items[0]);
            search.Text = "找不到的词";
            Assert.Empty(list.Items);
            Assert.True(search.IsVisible);
            search.Text = "第一行";
            Assert.Single(list.Items);
            search.Clear();
            var picker = (ComboBox)window.ThoughtsView.FindName("WorkPicker");
            Assert.Empty(picker.Items);
            ClickVisible((Button)window.ThoughtsView.FindName("ChooseWorkButton"));
            window.UpdateLayout();
            Assert.Contains(picker.Items.Cast<MediaWork>(), entry => entry.Id == work.Id);
            var pickerPanel = (FrameworkElement)window.ThoughtsView.FindName("WorkPickerPanel");
            ClickVisible(Assert.Single(Descendants(pickerPanel).OfType<Button>(), button => Equals(button.Content, "收起")));
            Assert.False(pickerPanel.IsVisible);
            window.ThoughtsView.Render(Enumerable.Range(1, 500).Select(i =>
                new ThoughtSummary(new MediaWork { Title = $"作品 {i}", Kind = "book" }, null, "随记", 1, note.CreatedAt)).ToArray());
            AssertVirtualizedList(list, 500);
            window.OpenThoughtsAsync(work.Id).GetAwaiter().GetResult();
            AssertSharedShell(window, "ThoughtsButton");
            Assert.Equal("返回思绪", ((Button)window.WorkThoughtsView.FindName("BackButton")).Content);
            ClickVisible((Button)window.WorkThoughtsView.FindName("WorkDetailButton"));
            DrainDispatcher(window.Dispatcher);
            Assert.Equal(LibraryPageKind.Detail, window.CurrentPage);
            AssertSharedShell(window, "ThoughtsButton");
            Assert.False(((Button)window.DetailView.FindName("OpenThoughtsButton")).IsVisible);
            window.GoBack();
            DrainDispatcher(window.Dispatcher);
            Assert.Equal(LibraryPageKind.WorkThoughts, window.CurrentPage);
            window.GoBack();
            DrainDispatcher(window.Dispatcher);
            Assert.Equal(LibraryPageKind.Thoughts, window.CurrentPage);
            window.ShowLibrary();
            window.OpenWorkAsync(work.Id).GetAwaiter().GetResult();
            window.OpenThoughtsAsync(work.Id).GetAwaiter().GetResult();
            Assert.Equal("返回作品", ((Button)window.WorkThoughtsView.FindName("BackButton")).Content);
            Assert.False(((Button)window.WorkThoughtsView.FindName("WorkDetailButton")).IsVisible);
            foreach (var (width, height, name) in new[] { (980, 640, "thoughts-compact.png"), (1400, 900, "thoughts-wide.png") })
            {
                window.Width = width; window.Height = height; window.UpdateLayout();
                SettleAnimations();
                Assert.True(((Button)window.WorkThoughtsView.FindName("EditOriginButton")).IsVisible);
                var thoughtsScroll = window.WorkThoughtsView.DetailScroll;
                AssertScrollAccess(thoughtsScroll);
                Assert.InRange(thoughtsScroll.ScrollableHeight, 0, 1);
                SaveSnapshot(window, name);
            }
            var notes = Enumerable.Range(1, 500).Select(i => new ThoughtNote
            {
                Id = $"{i:000}", WorkId = work.Id, LoggedOn = note.LoggedOn, CreatedAt = note.CreatedAt, Content = $"摘录 {i}"
            }).ToArray();
            window.WorkThoughtsView.Clear();
            window.WorkThoughtsView.Render(new WorkThoughts(work, null, notes));
            var thread = (ListBox)window.WorkThoughtsView.FindName("NoteList");
            Assert.Equal("500", thread.Items.OfType<ThoughtNoteCard>().First().Value.Id);
            AssertVirtualizedList(thread, notes.Length + 1);
            window.GoBack();
            DrainDispatcher(window.Dispatcher);
            Assert.Equal(LibraryPageKind.Detail, window.CurrentPage);
            window.GoBack();
            DrainDispatcher(window.Dispatcher);
            Assert.Equal(LibraryPageKind.Library, window.CurrentPage);
            Assert.Empty(library.Experiences.GetExperiencesAsync(work.Id).GetAwaiter().GetResult());
        }
        finally { window.Close(); }

        var dialog = new ThoughtNoteWindow(work.Id, note, editing: false);
        Assert.Equal(Visibility.Collapsed, ((Button)dialog.FindName("DeleteButton")).Visibility);
        Exception? failure = null;
        dialog.Dispatcher.BeginInvoke(DispatcherPriority.ContextIdle, new Action(() =>
        {
            try
            {
                var content = (TextBox)dialog.FindName("ContentBox");
                var save = (Button)dialog.FindName("SaveButton");
                content.Text = " \r\n ";
                Assert.False(save.IsEnabled);
                content.Text = note.Content;
                Assert.True(save.IsEnabled);
                save.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            }
            catch (Exception exception) { failure = exception; dialog.Close(); }
        }));
        Assert.True(dialog.ShowDialog());
        if (failure is not null) ExceptionDispatchInfo.Capture(failure).Throw();
        Assert.Equal(note.Content, dialog.Note!.Content);
        Assert.Equal(note.Id, dialog.Note.Id);
    }

    private static void AssertVirtualizedList(ListBox list, int count)
    {
        list.UpdateLayout();
        Assert.Equal(count, list.Items.Count);
        Assert.NotNull(list.ItemContainerGenerator.ContainerFromIndex(0));
        Assert.Null(list.ItemContainerGenerator.ContainerFromIndex(count - 1));
        list.ScrollIntoView(list.Items[count - 1]);
        DrainDispatcher(list.Dispatcher);
        Assert.NotNull(list.ItemContainerGenerator.ContainerFromIndex(count - 1));
    }

    private static void AssertThoughtsReturnPositions(TempDatabase context)
    {
        var library = new LibraryApplication(context.Database);
        var work = new MediaWork { Title = "长记录返回位置", Kind = "book" };
        library.AddWorkAsync(work).GetAwaiter().GetResult();
        for (var index = 0; index < 6; index++)
        {
            library.SaveThoughtNoteAsync(new ThoughtNote
            {
                WorkId = work.Id,
                Content = string.Join("\n", Enumerable.Repeat($"第 {index + 1} 则随记，回来时应继续阅读这一段。", 8))
            }, editing: false).GetAwaiter().GetResult();
            library.SaveCompletionAsync(new MediaExperience
            {
                WorkId = work.Id, CompletedOn = new DateOnly(2026, 10, index + 1),
                Notes = string.Join("\n", Enumerable.Repeat("本次阅读留下的长感想。", 25))
            }, editing: false).GetAwaiter().GetResult();
        }
        var window = new MainWindow(library) { Width = 980, Height = 640 };
        try
        {
            window.InitializeLibraryAsync().GetAwaiter().GetResult();
            window.Show();
            window.ShowThoughtsAsync().GetAwaiter().GetResult();
            window.OpenThoughtsAsync(work.Id).GetAwaiter().GetResult();
            window.UpdateLayout();
            var thoughtsScroll = window.WorkThoughtsView.DetailScroll;
            Assert.True(thoughtsScroll.ScrollableHeight > 300);
            thoughtsScroll.ScrollToVerticalOffset(300);
            window.UpdateLayout();
            var thoughtOffset = thoughtsScroll.VerticalOffset;
            var thread = (ListBox)window.WorkThoughtsView.FindName("NoteList");
            var firstNote = thread.Items[1];
            var workButton = Assert.Single(Descendants((FrameworkElement)window.WorkThoughtsView.FindName("WorkActions"))
                .OfType<Button>(), button => Equals(button.Content, "作品详情"));
            ClickVisible(workButton);
            DrainDispatcher(window.Dispatcher);
            var renamed = new MediaWork { Id = work.Id, Kind = work.Kind, Title = "改名后的作品" };
            window.ApplyChangeAsync(library.EditWorkAsync(renamed).GetAwaiter().GetResult()).GetAwaiter().GetResult();
            ClickVisible((Button)window.DetailView.FindName("BackButton"));
            DrainDispatcher(window.Dispatcher);
            Assert.Equal(LibraryPageKind.WorkThoughts, window.CurrentPage);
            Assert.Equal(renamed.Title, window.WorkThoughtsView.Work!.Title);
            Assert.Same(firstNote, thread.Items[1]);
            Assert.InRange(Math.Abs(thoughtsScroll.VerticalOffset - thoughtOffset), 0, 1);

            window.ShowLibrary();
            window.OpenWorkAsync(work.Id).GetAwaiter().GetResult();
            window.UpdateLayout();
            var detailScroll = window.DetailView.DetailScroll;
            var allHistory = (System.Windows.Controls.Primitives.ToggleButton)window.DetailView.FindName("AllHistoryToggle");
            var latest = (ContentControl)window.DetailView.FindName("LatestCompletedRecord");
            allHistory.IsChecked = true;
            window.UpdateLayout();
            Assert.True(detailScroll.ScrollableHeight > 300);
            detailScroll.ScrollToVerticalOffset(300);
            window.UpdateLayout();
            var thoughtsButton = (Button)window.DetailView.FindName("OpenThoughtsButton");
            thoughtsButton.BringIntoView();
            window.UpdateLayout();
            var detailOffset = detailScroll.VerticalOffset;
            ClickVisible(thoughtsButton);
            DrainDispatcher(window.Dispatcher);
            ClickVisible((Button)window.WorkThoughtsView.FindName("BackButton"));
            DrainDispatcher(window.Dispatcher);
            Assert.Equal(LibraryPageKind.Detail, window.CurrentPage);
            Assert.True(allHistory.IsChecked);
            Assert.Contains(Descendants(latest).OfType<TextBlock>(), note => note.Name == "ArchiveNotes" && note.IsVisible);
            Assert.InRange(Math.Abs(detailScroll.VerticalOffset - detailOffset), 0, 1);
        }
        finally { window.Close(); }
    }
}
