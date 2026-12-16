using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using Yiye.Data;
using Yiye.Models;
using Yiye.Operations;
using Yiye.Presentation;

namespace Yiye.Tests;

public sealed partial class UiSmokeTests
{
    private static void AssertWorkTagFlow(TempDatabase context)
    {
        var repository = new TagRepository(context.Database);
        var book = new MediaWork { Title = "带标签的书", Kind = "book" };
        var secondBook = new MediaWork { Title = "同主题的书", Kind = "book" };
        var film = new MediaWork { Title = "同主题的影视", Kind = "screen" };
        foreach (var work in new[] { book, secondBook, film }) context.Works.AddWorkAsync(work).GetAwaiter().GetResult();
        foreach (var (work, score) in new[] { (book, 2), (secondBook, 4), (film, 3) })
            context.Experiences.AddExperienceAsync(new MediaExperience
            {
                WorkId = work.Id, CompletedOn = new DateOnly(2026, 11, 7),
                Allure = 2, Immersion = score, Rationality = score, Illumination = score
            }).GetAwaiter().GetResult();
        repository.AttachAsync(secondBook.Id, "建筑美学").GetAwaiter().GetResult();
        var window = new MainWindow(new LibraryApplication(context.Database));
        void Open(MediaWork work)
        {
            window.OpenWorkAsync(work.Id).GetAwaiter().GetResult();
            window.UpdateLayout();
        }
        Button TagButton(FrameworkElement root, string name) =>
            Assert.Single(Descendants(root).OfType<Button>(), item => item.Tag is WorkTag tag &&
                tag.Name == name && Equals(item.Content, name));
        Border CoverGrade(string workId)
        {
            var item = Assert.Single(WorkTiles((FrameworkElement)Find(window, "WorkList")),
                element => element.DataContext is WorkCard work && work.Id == workId);
            return Assert.Single(Descendants(item).OfType<Border>(), element => element.Name == "CoverTagGrade");
        }
        void AddTag(string name, bool fromSuggestion = false)
        {
            ClickVisible((Button)Find(window, "AddTagButton"));
            var input = (TextBox)Find(window, "WorkTagInput");
            input.Text = name;
            window.UpdateLayout();
            var editor = (FrameworkElement)Find(window, "TagEditor");
            var action = fromSuggestion
                ? Assert.Single(Descendants(editor).OfType<Button>(), button => Equals(button.Tag, name))
                : Assert.Single(Descendants(editor).OfType<Button>(), button => Equals(button.Content, "添加"));
            ClickVisible(action);
            DrainDispatcher(window.Dispatcher);
            window.UpdateLayout();
            Assert.Contains(window.DetailView.Work!.Tags, tag => tag.Name == name);
        }

        try
        {
            window.InitializeLibraryAsync().GetAwaiter().GetResult();
            window.Show();
            window.ShowLibrary();
            ClickVisible((Button)Find(window, "ScreenFilterButton"));
            window.UpdateLayout();
            var tagToggle = (ToggleButton)Find(window, "TagFilterToggle");
            Assert.True(tagToggle.IsVisible);
            Assert.False(tagToggle.IsEnabled);
            Open(book);
            AddTag("建筑美学", fromSuggestion: true);
            AddTag("会重读");
            Open(film);
            AddTag("建筑美学");
            Assert.True(tagToggle.IsEnabled);
            ClickVisible(TagButton((FrameworkElement)Find(window, "WorkTagList"), "建筑美学"));
            Assert.Equal("screen", window.LibraryView.Selection.Kind);
            Assert.Equal(film.Id, Assert.Single(window.LibraryView.VisibleWorks).Id);
            window.UpdateLayout();
            string GradeText(Border grade) => Assert.Single(Descendants(grade).OfType<TextBlock>()).Text;
            Assert.Equal("S", GradeText(CoverGrade(film.Id)));

            Open(book);
            ClickVisible(TagButton((FrameworkElement)Find(window, "WorkTagList"), "建筑美学"));
            Assert.Equal("book", window.LibraryView.Selection.Kind);
            Assert.Equal(2, window.LibraryView.VisibleWorks.Count);
            window.UpdateLayout();
            var bookGrade = CoverGrade(book.Id);
            Assert.True(bookGrade.IsVisible);
            Assert.Equal("C", GradeText(bookGrade));
            Assert.Equal("S", GradeText(CoverGrade(secondBook.Id)));
            Assert.Contains("共 2 部", Assert.IsType<string>(bookGrade.ToolTip));
            Assert.Equal(HorizontalAlignment.Left, bookGrade.HorizontalAlignment);
            Assert.Equal(VerticalAlignment.Top, bookGrade.VerticalAlignment);
            var bookList = (FrameworkElement)Find(window, "WorkList");
            Assert.DoesNotContain(Descendants(bookList).OfType<Control>(),
                element => element.Name == "ShelfFallbackIcon" && element.IsVisible);
            SaveSnapshot(window, "work-tags-with-grades.png");
            tagToggle.IsChecked = false;
            tagToggle.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            window.UpdateLayout();
            Assert.Equal("建筑美学", ((TextBlock)Find(window, "TagFilterLabel")).Text);
            Assert.False(((Border)Find(window, "TagFilterBar")).IsVisible);
            Assert.Equal("S", GradeText(CoverGrade(secondBook.Id)));
            tagToggle.IsChecked = true;
            tagToggle.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            window.UpdateLayout();

            var search = (TextBox)Find(window, "GlobalSearchBox");
            search.Text = book.Title;
            search.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(search),
                Environment.TickCount, Key.Enter) { RoutedEvent = Keyboard.KeyDownEvent });
            window.UpdateLayout();
            Assert.Equal("C", Assert.Single(window.LibraryView.VisibleWorks).TagStanding?.Grade);
            ClickVisible((Button)Find(window, "GlobalSearchClearButton"));
            Assert.Empty(window.LibraryView.Selection.Query);
            Assert.Single(window.LibraryView.Selection.SelectedTagIds);
            Assert.Equal(2, window.LibraryView.VisibleWorks.Count);
            window.LibraryView.SetMonthView(true);
            window.LibraryView.OpenMonth("2026-11");
            window.UpdateLayout();
            Assert.False(CoverGrade(book.Id).IsVisible);
            window.LibraryView.SetMonthView(false);
            window.UpdateLayout();
            var choice = Assert.Single(Descendants((FrameworkElement)Find(window, "BookTagChoices")).OfType<ToggleButton>(),
                item => item.Tag is WorkTag tag && tag.Name == "会重读");
            choice.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            Assert.Equal(book.Id, Assert.Single(window.LibraryView.VisibleWorks).Id);
            Assert.True(choice.IsChecked);
            window.UpdateLayout();
            Assert.False(CoverGrade(book.Id).IsVisible);
            Assert.Contains(Descendants(bookList).OfType<Control>(),
                element => element.Name == "ShelfFallbackIcon" && element.IsVisible);
            SaveSnapshot(window, "work-tags-filter.png");
            ClickVisible((Button)Find(window, "ClearTagsButton"));
            Assert.Empty(window.LibraryView.Selection.SelectedTagIds);
            Assert.Equal(2, window.LibraryView.VisibleWorks.Count(item => item.Id == book.Id || item.Id == secondBook.Id));
            window.UpdateLayout();
            Assert.False(CoverGrade(book.Id).IsVisible);

            ClickVisible((Button)window.FindName("SettingsButton"));
            window.UpdateLayout();
            var settings = (FrameworkElement)window.FindName("SettingsPage");
            var organizer = Assert.Single(Descendants(settings).OfType<Expander>(),
                item => Equals(item.Header, "标签整理"));
            organizer.IsExpanded = true;
            window.UpdateLayout();
            SaveSnapshot(window, "settings-tags.png");
            Button TagAction(string action) =>
                Assert.Single(Descendants((FrameworkElement)settings.FindName("SettingsBookTags")).OfType<Button>(),
                    item => item.Tag is WorkTag tag && tag.Name == "建筑美学" && Equals(item.Content, action));
            ClickVisible(TagAction("合并"));
            window.UpdateLayout();
            var mergeEditor = (FrameworkElement)settings.FindName("TagMergeEditor");
            Assert.True(mergeEditor.IsVisible);
            ClickVisible(Assert.Single(Descendants(mergeEditor).OfType<Button>(), item => Equals(item.Content, "取消")));
            Assert.False(mergeEditor.IsVisible);
            ClickVisible(TagAction("重命名"));
            ((TextBox)settings.FindName("TagRenameInput")).Text = "空间美学";
            window.UpdateLayout();
            ClickVisible(Assert.Single(Descendants((FrameworkElement)settings.FindName("TagRenameEditor")).OfType<Button>(),
                item => Equals(item.Content, "保存名称")));
            DrainDispatcher(window.Dispatcher);
            Assert.False(((FrameworkElement)settings.FindName("TagRenameEditor")).IsVisible);
            Open(book);
            var remove = Assert.Single(Descendants((FrameworkElement)Find(window, "WorkTagList")).OfType<Button>(),
                item => item.Tag is WorkTag tag && tag.Name == "空间美学" && Equals(item.Content, "×"));
            ClickVisible(remove);
            DrainDispatcher(window.Dispatcher);
            Assert.DoesNotContain(window.DetailView.Work!.Tags, tag => tag.Name == "空间美学");
            Open(film);
            Assert.Equal("建筑美学", Assert.Single(window.DetailView.Work!.Tags).Name);
            SaveSnapshot(window, "work-tags-detail.png");
        }
        finally { window.Close(); }
    }
}
