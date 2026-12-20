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
        var list = (FrameworkElement)Find(window, "WorkTagList");
        var edit = (Button)Find(window, "AddTagButton");
        var picker = (WrapPanel)Find(window, "SealPicker");
        RadioButton Option(TagSeal seal) =>
            Assert.Single(picker.Children.OfType<RadioButton>(), button => Equals(button.Tag, seal));
        Control SealOf(ButtonBase button) => Assert.Single(Descendants(button).OfType<Control>(), c => c.Name == "Seal");
        void AddTag(string name, bool fromSuggestion = false, TagSeal? seal = null, string? parent = null)
        {
            ClickVisible(edit);
            var parents = (ComboBox)Find(window, "WorkTagParent");
            Assert.Equal(0, parents.SelectedIndex);
            if (parent is not null)
            {
                parents.SelectedItem = parent;
                Assert.True(parents.SelectedIndex > 0);
            }
            var input = (TextBox)Find(window, "WorkTagInput");
            input.Text = name;
            window.UpdateLayout();
            if (seal is { } choice)
            {
                Assert.True(picker.IsVisible);
                Option(choice).IsChecked = true;
            }
            if (fromSuggestion) Assert.False(picker.IsVisible);
            var editor = (FrameworkElement)Find(window, "TagEditor");
            var action = fromSuggestion
                ? TagButton(editor, name)
                : Assert.Single(Descendants(editor).OfType<Button>(), button => Equals(button.Content, "添加"));
            ClickVisible(action);
            DrainDispatcher(window.Dispatcher);
            window.UpdateLayout();
            var fullName = parent is null ? name : $"{parent}/{name}";
            Assert.Contains(window.DetailView.Work!.Tags, tag => tag.Name == fullName);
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
            AddTag("会重读", seal: TagSeal.Bamboo);
            Assert.Equal(TagSeal.Bamboo, SealOf(TagButton(list, "会重读")).Tag);
            Assert.DoesNotContain(Descendants(list).OfType<Button>(), b => Equals(b.Content, "×") && b.IsVisible);
            ClickVisible(edit);
            ClickVisible(TagButton(list, "建筑美学"));
            Assert.True(picker.IsVisible);
            Assert.True(Selector.GetIsSelected(SealOf(TagButton(list, "建筑美学"))));
            Assert.False(Selector.GetIsSelected(SealOf(TagButton(list, "会重读"))));
            Assert.True(Option(TagSeal.Book).IsChecked);
            Assert.Equal(Enum.GetValues<TagSeal>().Length, picker.Children.OfType<RadioButton>().Count());
            Option(TagSeal.HanGate).IsChecked = true;
            DrainDispatcher(window.Dispatcher);
            window.UpdateLayout();
            Assert.True(Option(TagSeal.HanGate).IsChecked);
            Assert.Equal(TagSeal.HanGate, SealOf(TagButton(list, "建筑美学")).Tag);
            Assert.Equal(TagSeal.Bamboo, SealOf(TagButton(list, "会重读")).Tag);
            AssertNoOverlap(picker.Children.OfType<FrameworkElement>(), picker);
            SaveSnapshot(window, "work-seal-picker.png");
            var input = (TextBox)Find(window, "WorkTagInput");
            input.Text = "#";
            Option(TagSeal.People).IsChecked = true;
            input.Text = "尚未添加";
            Option(TagSeal.Palace).IsChecked = true;
            input.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(input),
                Environment.TickCount, Key.Escape) { RoutedEvent = Keyboard.PreviewKeyDownEvent });
            window.UpdateLayout();
            Assert.False(picker.IsVisible);
            Assert.True(Selector.GetIsSelected(SealOf(TagButton(list, "会重读"))));
            Assert.Equal(2, window.DetailView.Work!.Tags.Count);
            Open(secondBook);
            Assert.Equal(TagSeal.HanGate, SealOf(TagButton(list, "建筑美学")).Tag);
            Open(film);
            AddTag("建筑美学");
            Assert.Equal(TagSeal.Moon, SealOf(TagButton(list, "建筑美学")).Tag);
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
            var active = Assert.Single(Descendants((FrameworkElement)Find(window, "BookTagChoices")).OfType<ToggleButton>(),
                item => item.IsChecked == true);
            Assert.Equal(TagSeal.HanGate, SealOf(active).Tag);
            Assert.True(Selector.GetIsSelected(SealOf(active)));
            var nonActive = Assert.Single(Descendants((FrameworkElement)Find(window, "BookTagChoices")).OfType<ToggleButton>(),
                item => item.IsChecked == false);
            Assert.False(Selector.GetIsSelected(SealOf(nonActive)));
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
            var collapsedSeal = (Control)Find(window, "TagFilterSeal");
            Assert.True(collapsedSeal.IsVisible);
            Assert.Equal(TagSeal.HanGate, collapsedSeal.Tag);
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
            ClickVisible(TagAction("编辑"));
            ((TextBox)settings.FindName("TagRenameInput")).Text = "空间美学";
            window.UpdateLayout();
            ClickVisible(Assert.Single(Descendants((FrameworkElement)settings.FindName("TagRenameEditor")).OfType<Button>(),
                item => Equals(item.Content, "保存修改")));
            DrainDispatcher(window.Dispatcher);
            Assert.False(((FrameworkElement)settings.FindName("TagRenameEditor")).IsVisible);
            Open(book);
            Assert.Equal(TagSeal.HanGate, SealOf(TagButton(list, "空间美学")).Tag);
            ClickVisible(edit);
            window.UpdateLayout();
            var remove = Assert.Single(Descendants((FrameworkElement)Find(window, "WorkTagList")).OfType<Button>(),
                item => item.Tag is WorkTag tag && tag.Name == "空间美学" && Equals(item.Content, "×"));
            ClickVisible(remove);
            DrainDispatcher(window.Dispatcher);
            Assert.DoesNotContain(window.DetailView.Work!.Tags, tag => tag.Name == "空间美学");
            Open(film);
            Assert.Equal("建筑美学", Assert.Single(window.DetailView.Work!.Tags).Name);
            SaveSnapshot(window, "work-tags-detail.png");

            Open(book);
            AddTag("中国史/元明清");
            Open(secondBook);
            AddTag("秦汉", parent: "中国史");
            Open(film);
            AddTag("中国史/秦汉");
            AssertTagHierarchy(window, settings, book, secondBook, film);
        }
        finally { window.Close(); }
    }

    private static void AssertTagHierarchy(MainWindow window, FrameworkElement settings, MediaWork book, MediaWork second, MediaWork film)
    {
        var rows = (FrameworkElement)settings.FindName("SettingsBookTags");
        Button Action(string name, string action) => Assert.Single(Descendants(rows).OfType<Button>(),
            button => button.Tag is WorkTag tag && tag.Name == name && (button.Name == action || Equals(button.Content, action)));
        void Click(Button button)
        {
            ClickVisible(button);
            DrainDispatcher(window.Dispatcher);
            window.UpdateLayout();
        }
        Click((Button)window.FindName("SettingsButton"));
        Assert.False(Action("中国史", "合并").IsEnabled);
        Assert.False(Action("中国史", "删除").IsEnabled);
        Assert.False(Action("中国史/元明清", "MoveTagUp").IsEnabled);
        Click(Action("中国史/秦汉", "MoveTagUp"));
        Assert.False(Action("中国史/秦汉", "MoveTagUp").IsEnabled);
        Click(Action("中国史", "MoveTagUp"));
        Click(Action("中国史", "MoveTagUp"));
        Assert.False(Action("中国史", "MoveTagUp").IsEnabled);
        Click(Action("中国史", "编辑"));
        var parents = (ComboBox)settings.FindName("TagRenameParent");
        Assert.False(parents.IsEnabled);
        var seals = (WrapPanel)settings.FindName("TagRenameSeal");
        seals.Children.OfType<RadioButton>().Single(b => Equals(b.Tag, TagSeal.Bamboo)).IsChecked = true;
        Button Save() => Assert.Single(Descendants((FrameworkElement)settings.FindName("TagRenameEditor")).OfType<Button>(),
            b => Equals(b.Content, "保存修改"));
        Click(Save());
        SaveSnapshot(window, "tag-levels-settings.png");
        window.OpenWorkAsync(book.Id).GetAwaiter().GetResult();
        window.UpdateLayout();
        Assert.Equal(["中国史/元明清", "会重读"], window.DetailView.Work!.Tags.Select(tag => tag.Name));
        Click(Assert.Single(Descendants((FrameworkElement)Find(window, "WorkTagList")).OfType<Button>(),
            button => Equals(button.Content, "中国史/元明清")));
        Assert.Equal("S", Assert.Single(window.LibraryView.VisibleWorks).TagStanding?.Grade);
        var choices = (FrameworkElement)Find(window, "BookTagChoices");
        ToggleButton Choice(string name) => Assert.Single(Descendants(choices).OfType<ToggleButton>(),
            button => button.Tag is WorkTag tag && tag.Name == name);
        void Filter(string name)
        {
            Choice(name).RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            window.UpdateLayout();
            Assert.True(Choice(name).IsChecked);
            Assert.Single(window.LibraryView.Selection.SelectedTagIds);
        }
        Assert.Equal(["中国史", "秦汉", "元明清", "空间美学", "会重读"],
            Descendants(choices).OfType<ToggleButton>().Select(button => (string)button.Content));
        Filter("中国史");
        Assert.Equal(TagSeal.Bamboo, ((WorkTag)Choice("中国史").Tag).Seal);
        Assert.False(Choice("中国史/元明清").IsChecked);
        Assert.Equal(2, window.LibraryView.VisibleWorks.Count);
        Assert.Equal("C", window.LibraryView.VisibleWorks.Single(work => work.Id == book.Id).TagStanding?.Grade);
        Assert.Equal("S", window.LibraryView.VisibleWorks.Single(work => work.Id == second.Id).TagStanding?.Grade);
        SaveSnapshot(window, "tag-levels-library.png");
        Filter("中国史/秦汉");
        Assert.Equal(second.Id, Assert.Single(window.LibraryView.VisibleWorks).Id);
        Click((Button)window.FindName("SettingsButton"));
        Click(Action("中国史/秦汉", "编辑"));
        Assert.Equal("中国史", parents.SelectedItem);
        Assert.Equal("秦汉", ((TextBox)settings.FindName("TagRenameInput")).Text);
        parents.SelectedItem = "空间美学";
        Click(Save());
        window.ShowLibrary();
        window.UpdateLayout();
        Assert.True(Choice("空间美学/秦汉").IsChecked);
        Assert.Equal(second.Id, Assert.Single(window.LibraryView.VisibleWorks).Id);
        Click((Button)Find(window, "ScreenFilterButton"));
        var screen = (FrameworkElement)Find(window, "ScreenTagChoices");
        var screenRoot = Assert.Single(Descendants(screen).OfType<ToggleButton>(), b => Equals(b.Content, "中国史"));
        screenRoot.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        Assert.Equal(TagSeal.Moon, ((WorkTag)screenRoot.Tag).Seal);
        Assert.Equal(film.Id, Assert.Single(window.LibraryView.VisibleWorks).Id);
    }
}
