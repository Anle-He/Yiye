using Yiye.Operations;
using Yiye.Presentation;
using Yiye.Behaviors;
using System.Diagnostics;
using System.Runtime.ExceptionServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Threading;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Yiye.Models;
using Yiye.Controls;
using Yiye.Data;

namespace Yiye.Tests;

public sealed class UiSmokeTests
{
    [Fact]
    [Trait("Category", "Manual")]
    public async Task CoreWindowInteractionsAndAdaptiveLayoutsPreserveLibraryBehavior()
    {
        await using var context = await TempDatabase.CreateAsync();
        await using var coverContext = await TempDatabase.CreateAsync();
        await using var tagContext = await TempDatabase.CreateAsync();
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                var application = new Yiye.App(launchWindow: false);
                application.InitializeComponent();
                var mainWindow = new MainWindow(new LibraryApplication(context.Database));
                var layoutCover = Path.Combine(context.Root, "layout-cover.png");
                var layoutEncoder = new PngBitmapEncoder();
                layoutEncoder.Frames.Add(BitmapFrame.Create(BitmapSource.Create(2, 3, 96, 96,
                    PixelFormats.Bgr24, null, Enumerable.Repeat((byte)120, 18).ToArray(), 6)));
                using (var output = File.Create(layoutCover)) layoutEncoder.Save(output);
                AssertInlineCoverChange(coverContext, layoutCover);
                AssertExperienceRatingTemplate(mainWindow);
                AssertDashboardLayout(mainWindow, layoutCover);
                AssertDetailLayout(context, layoutCover);
                AssertLibraryCoverLoading(context, layoutCover);
                AssertStartupCoverPreloadIsReleased(context, layoutCover);
                AssertWorkTagFlow(tagContext);
                AssertLibraryLayout(context, layoutCover);
                AssertMonthFiltering();
                var addWork = new AddWorkWindow();
                var addExperience = new AddExperienceWindow("ui-test", "screen");
                var completedOn = Assert.IsType<DatePicker>(addExperience.FindName("CompletedOnPicker"));
                Assert.NotNull(completedOn.SelectedDate);
                var dateError = Assert.IsType<TextBlock>(addExperience.FindName("DateError"));
                var saveButton = Assert.IsAssignableFrom<Button>(addExperience.FindName("SaveButton"));
                var deleteButton = Assert.IsAssignableFrom<Button>(addExperience.FindName("DeleteButton"));
                Assert.Equal(Visibility.Collapsed, deleteButton.Visibility);
                completedOn.SelectedDate = null;
                saveButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Assert.Equal(Visibility.Visible, dateError.Visibility);
                Assert.Null(addExperience.Experience);

                var editExperience = new AddExperienceWindow("ui-test", "book", new MediaExperience
                {
                    WorkId = "ui-test",
                    CompletedOn = new DateOnly(2026, 8, 29),
                    Illumination = 4,
                    Notes = "保留原记录的感想"
                });
                Assert.Equal(Visibility.Visible, Assert.IsAssignableFrom<Button>(editExperience.FindName("DeleteButton")).Visibility);
                AssertEditedRatingsAreSaved(editExperience);
                editExperience.Close();

                var covers = new ManageCoversWindow(context.Covers, new Yiye.Models.MediaWork
                {
                    Id = "ui-cover-work",
                    Title = "ui-cover-test",
                    Kind = "book"
                });
                covers.Show();
                covers.UpdateLayout();
                Assert.True(covers.ActualWidth >= 720);
                Assert.True(covers.ActualHeight >= 540);
                SaveSnapshot(covers, "cover-gallery.png");
                covers.Close();

                SnapshotWindow(addWork, "add-work.png");
                SnapshotWindow(addExperience, "add-experience.png");

                AssertExplicitWorkSelection(context);
                AssertCoverLoadFailure(context, application);
                AssertCoverSaveFinishesBeforeClosing(context, application);
                AssertNavigationAndAdaptiveLayout(context);
                AssertThoughtsFlow(context);
                AssertFirstUseAndThoughtEditing();
                AssertThoughtsReturnPositions(context);
                AssertHistoricalCompletionAndMonthTransition();

                addExperience.Close();
                addWork.Close();
                mainWindow.Close();
                application.Shutdown();
            }
            catch (Exception exception)
            {
                failure = exception;
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();

        if (failure is not null)
        {
            ExceptionDispatchInfo.Capture(failure).Throw();
        }
    }

    private static void AssertInlineCoverChange(TempDatabase context, string coverPath)
    {
        var library = new LibraryApplication(context.Database);
        var work = new MediaWork { Title = "换封面交互检查", Kind = "book" };
        library.AddWorkAsync(work).GetAwaiter().GetResult();
        Task.Run(() => library.Covers.AddCoversAsync(work.Id, [coverPath, coverPath])).GetAwaiter().GetResult();
        library.SaveCompletionAsync(new MediaExperience { WorkId = work.Id, CompletedOn = new DateOnly(2026, 1, 1) },
            editing: false).GetAwaiter().GetResult();
        var covers = library.Covers.GetCoversAsync(work.Id).GetAwaiter().GetResult();
        var window = new MainWindow(library);
        try
        {
            window.InitializeLibraryAsync().GetAwaiter().GetResult();
            window.Show();
            window.OpenWorkAsync(work.Id).GetAwaiter().GetResult();
            window.UpdateLayout();
            var toggle = (ToggleButton)window.DetailView.FindName("ChangeCoverToggle");
            var panel = (Border)window.DetailView.FindName("CoverPickerPanel");
            var picker = (ItemsControl)window.DetailView.FindName("CoverChoices");
            Assert.True(toggle.IsVisible);
            Assert.False(panel.IsVisible);
            toggle.IsChecked = true;
            window.UpdateLayout();
            Assert.True(panel.IsVisible);
            var choices = Descendants(picker).OfType<Button>().ToArray();
            Assert.Equal(2, choices.Length);
            var coverPlate = (FrameworkElement)window.DetailView.FindName("CoverPlate");
            var compactPickerWidth = panel.ActualWidth;
            var coverLeft = window.DetailView.CoverAnchor!.TranslatePoint(new Point(), coverPlate).X;
            Assert.InRange(Math.Abs(panel.TranslatePoint(new Point(), coverPlate).X - coverLeft), 0, 2);
            Assert.InRange(compactPickerWidth, 1, coverPlate.ActualWidth / 2);
            var originalRecord = window.DetailView.CompletedExperiences.Single();
            var originalImage = window.DetailView.CoverImageSource;
            ClickVisible(choices[1]);
            DrainDispatcher(window.Dispatcher);
            Assert.True(panel.IsVisible);
            Assert.Same(choices[1], Descendants(picker).OfType<Button>().Last());
            Assert.Same(originalRecord, window.DetailView.CompletedExperiences.Single());
            Assert.NotSame(originalImage, window.DetailView.CoverImageSource);
            Assert.Equal(covers[1].FilePath, window.DetailView.Work!.PrimaryCoverPath);
            Assert.Equal(covers[1].Id, library.Covers.GetCoversAsync(work.Id).GetAwaiter().GetResult()[0].Id);
            Assert.Equal("封面 2（主封面）", System.Windows.Automation.AutomationProperties.GetName(choices[1]));
            window.GoBack();
            window.UpdateLayout();
            var recent = Assert.Single(Descendants(window.HomeView).OfType<Image>(),
                image => image.Name == "RecentCoverImage" && image.DataContext is ShowcaseCard card && card.WorkId == work.Id);
            Assert.Equal(covers[1].FilePath, ShelfCoverLoading.GetPath(recent));
            WaitForCoverRequests([recent]);
            var dashboardCover = CoverMotion.Find(window.HomeView, work.Id);
            Assert.NotNull(dashboardCover);
            Assert.Equal(covers[1].FilePath, Assert.IsType<ShowcaseCard>(dashboardCover.DataContext).PrimaryCoverPath);
            window.OpenWorkAsync(work.Id).GetAwaiter().GetResult();
            Assert.Equal(covers[1].FilePath, window.DetailView.Work!.PrimaryCoverPath);
            Assert.False(panel.IsVisible);

            var manyCovers = Enumerable.Range(0, 20).Select(index => new WorkCover
            {
                WorkId = work.Id,
                FileName = covers[1].FileName,
                FilePath = covers[1].FilePath,
                SortOrder = index
            }).ToArray();
            window.DetailView.RenderCovers(window.DetailView.Work, manyCovers);
            toggle.IsChecked = true;
            window.UpdateLayout();
            var wrappedChoices = Descendants(picker).OfType<Button>().ToArray();
            Assert.Equal(20, wrappedChoices.Length);
            Assert.InRange(panel.ActualWidth, compactPickerWidth + 1, coverPlate.ActualWidth);
            Assert.True(wrappedChoices[^1].TranslatePoint(new Point(), picker).Y >
                        wrappedChoices[0].TranslatePoint(new Point(), picker).Y);
        }
        finally { window.Close(); }
    }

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
            Assert.Single(((ItemsControl)window.ThoughtsView.FindName("ThoughtList")).Items);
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
                var thoughtsScroll = (ScrollViewer)window.WorkThoughtsView.FindName("DetailScroll");
                AssertScrollAccess(thoughtsScroll);
                Assert.InRange(thoughtsScroll.ScrollableHeight, 0, 1);
                SaveSnapshot(window, name);
            }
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

    private static void AssertSharedShell(MainWindow window, string selectedButton)
    {
        var divider = Assert.IsType<Border>(window.FindName("ShellToolbarDivider"));
        var navigation = Assert.IsType<StackPanel>(window.FindName("ShellNavigation"));
        var selected = Assert.IsType<Button>(window.FindName(selectedButton));
        Assert.True(divider.IsVisible);
        Assert.True(navigation.IsVisible);
        Assert.Contains(selected, navigation.Children.OfType<Button>());
        Assert.True(Selector.GetIsSelected(selected));
    }

    private static void AssertFirstUseAndThoughtEditing()
    {
        var context = TempDatabase.CreateAsync().GetAwaiter().GetResult();
        var library = new LibraryApplication(context.Database);
        var window = new MainWindow(library);
        try
        {
            window.InitializeLibraryAsync().GetAwaiter().GetResult();
            window.Show();
            window.UpdateLayout();
            Assert.True(((FrameworkElement)window.HomeView.FindName("DashboardHero")).IsVisible);
            ClickVisible(Assert.Single(Descendants(window).OfType<Button>(), button =>
                button.IsVisible && System.Windows.Automation.AutomationProperties.GetName(button) == "设置"));
            Assert.Equal(LibraryPageKind.Settings, window.CurrentPage);
            AssertSharedShell(window, "SettingsButton");
            var settings = (FrameworkElement)window.FindName("SettingsPage");
            var mcp = Assert.IsType<CheckBox>(settings.FindName("McpEnabledCheckBox"));
            var background = Assert.IsType<CheckBox>(settings.FindName("McpBackgroundCheckBox"));
            var access = new Yiye.Data.McpAccess(context.Database.DatabasePath);
            Assert.False(mcp.IsChecked);
            Assert.False(background.IsChecked);
            Assert.False(background.IsEnabled);
            mcp.IsChecked = true;
            mcp.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
            Assert.True(access.IsEnabled);
            Assert.True(background.IsEnabled);
            background.IsChecked = true;
            background.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
            Assert.True(access.AllowsBackground);
            Assert.Equal(Visibility.Collapsed, ((TextBlock)settings.FindName("SettingsStatus")).Visibility);
            mcp.IsChecked = false;
            mcp.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
            Assert.False(access.IsEnabled);
            Assert.False(background.IsEnabled);
            ClickVisible((Button)window.FindName("HomeButton"));
            InteractWithDialog<AddWorkWindow>(window, (Button)window.FindName("GlobalAddWorkButton"), dialog =>
            {
                var title = (TextBox)dialog.FindName("TitleBox");
                var add = (Button)dialog.FindName("AddButton");
                title.Text = "   ";
                Assert.False(add.IsEnabled);
                title.Text = "初次使用的书";
                ((ComboBox)dialog.FindName("KindBox")).SelectedIndex = 0;
                ((TextBox)dialog.FindName("AuthorBox")).Text = "示例作者";
                ClickVisible(add);
            });
            Assert.Equal(LibraryPageKind.Detail, window.CurrentPage);
            var work = Assert.IsType<MediaWork>(window.DetailView.Work);
            Assert.Equal("初次使用的书", work.Title);
            Assert.Single(library.Works.GetWorksAsync().GetAwaiter().GetResult());

            var reading = Assert.IsType<ReadingCompletionPopover>(window.FindName("ReadingPopover"));
            var completionAction = (Button)window.DetailView.FindName("PrimaryExperienceButton");
            var readingDate = (DatePicker)reading.FindName("CompletedOnPicker");
            var allure = (RatingWheel)reading.FindName("AllureWheel");
            var saveReading = (Button)reading.FindName("SaveRatingButton");
            var ratingTitle = (TextBlock)reading.FindName("RatingTitle");
            var ratingStatus = (FrameworkElement)reading.FindName("RatingStatus");
            var completionFeedback = (TextBlock)window.DetailView.FindName("CompletionFeedback");
            ClickVisible(completionAction);
            window.UpdateLayout();
            DrainDispatcher(window.Dispatcher);
            Assert.True(reading.IsVisible, "The reading composer should open inside the detail view.");
            Assert.True(readingDate.IsVisible && allure.IsVisible && window.DetailView.IsVisible);
            Assert.True(reading.IsKeyboardFocusWithin);
            Assert.False(ratingStatus.IsVisible);
            Assert.DoesNotContain(window.OwnedWindows.OfType<Window>(), owned => owned.IsVisible);
            readingDate.SelectedDate = null;
            allure.Value = 2;
            Assert.False(ratingStatus.IsVisible);
            ClickVisible(saveReading);
            Assert.True(((TextBlock)reading.FindName("DateError")).IsVisible);
            Assert.True(allure.IsVisible);
            Assert.Equal(2, allure.Score);
            Assert.Empty(library.Experiences.GetExperiencesAsync(work.Id).GetAwaiter().GetResult());

            readingDate.SelectedDate = new DateTime(2026, 10, 1);
            Assert.False(((TextBlock)reading.FindName("DateError")).IsVisible);
            allure.Value = 1;
            SettleAnimations();
            SaveSnapshot(window, "reading-rating-one-dimension.png");

            allure.Value = 0;
            AssertRatingWheels(reading, existingIllumination: null);
            Assert.True(ratingStatus.IsVisible);
            Assert.Equal("2.3", ratingTitle.Text);
            SettleAnimations();
            AssertNoOverlap([
                allure,
                (RatingWheel)reading.FindName("ImmersionWheel"),
                (RatingWheel)reading.FindName("RationalityWheel"),
                (RatingWheel)reading.FindName("IlluminationWheel"),
                ratingStatus
            ], reading);
            var digits = Assert.IsType<StackPanel>(allure.Template.FindName("PART_Digits", allure));
            var selectedDigit = Assert.IsType<Border>(digits.Children[(int)allure.Value]);
            var center = selectedDigit.TranslatePoint(new Point(0, selectedDigit.ActualHeight / 2), allure);
            Assert.InRange(center.Y - allure.ActualHeight / 2, -1, 1);
            SaveSnapshot(window, "reading-rating-popover.png");
            Assert.Empty(library.Experiences.GetExperiencesAsync(work.Id).GetAwaiter().GetResult());
            ClickVisible((Button)reading.FindName("CancelButton"));
            Assert.False(reading.IsVisible);
            Assert.Same(completionAction, Keyboard.FocusedElement);
            Assert.Empty(library.Experiences.GetExperiencesAsync(work.Id).GetAwaiter().GetResult());

            var originalSize = new Size(window.Width, window.Height);
            window.Width = window.MinWidth;
            window.Height = window.MinHeight;
            window.UpdateLayout();
            ClickVisible(completionAction);
            SettleAnimations();
            var overlayScroll = (ScrollViewer)window.FindName("ReadingOverlayScroll");
            AssertScrollAccess(overlayScroll);
            readingDate.BringIntoView();
            window.UpdateLayout();
            AssertWithin(readingDate, overlayScroll);
            saveReading.BringIntoView();
            window.UpdateLayout();
            AssertWithin(saveReading, overlayScroll);
            var escape = new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(saveReading), Environment.TickCount, Key.Escape)
            { RoutedEvent = Keyboard.PreviewKeyDownEvent };
            saveReading.RaiseEvent(escape);
            Assert.True(escape.Handled);
            Assert.False(reading.IsVisible);
            Assert.Same(completionAction, Keyboard.FocusedElement);
            Assert.Empty(library.Experiences.GetExperiencesAsync(work.Id).GetAwaiter().GetResult());
            window.Width = originalSize.Width;
            window.Height = originalSize.Height;
            window.UpdateLayout();

            ClickVisible(completionAction);
            Assert.Null(allure.Score);
            readingDate.SelectedDate = new DateTime(2026, 10, 2);
            allure.Value = 3;
            ClickVisible(saveReading);
            DrainDispatcher(window.Dispatcher);
            Assert.False(reading.IsVisible);
            Assert.Same(completionAction, Keyboard.FocusedElement);
            Assert.True(completionFeedback.IsVisible);
            Assert.Equal("阅读记录已保存", completionFeedback.Text);
            Assert.Equal(AutomationLiveSetting.Polite, AutomationProperties.GetLiveSetting(completionFeedback));
            var completion = Assert.Single(library.Experiences.GetExperiencesAsync(work.Id).GetAwaiter().GetResult());
            Assert.Equal(3, completion.Allure);
            Assert.Null(completion.Immersion);
            Assert.Null(completion.Rationality);
            Assert.Null(completion.Illumination);
            Assert.Equal(new DateOnly(2026, 10, 2), completion.CompletedOn);
            Assert.Null(completion.Rank);
            Assert.Null(completion.Notes);
            Assert.Single(window.DetailView.CompletedExperiences);
            var latest = (ContentControl)window.DetailView.FindName("LatestCompletedRecord");
            Assert.Empty(Descendants(latest).OfType<Expander>());
            var editRecord = Assert.Single(Descendants(latest).OfType<Button>(), button => button.Name == "ArchiveEditButton");
            var date = Assert.Single(Descendants(latest).OfType<TextBlock>(), text => text.Name == "LatestArchiveDate");
            Assert.Equal("2026.10.02", date.Text);
            Assert.Equal("Georgia", date.FontFamily.Source);
            Assert.Equal(16, date.FontSize);
            var dateBounds = date.TransformToAncestor(latest).TransformBounds(new Rect(date.RenderSize));
            var editBounds = editRecord.TransformToAncestor(latest).TransformBounds(new Rect(editRecord.RenderSize));
            Assert.True(dateBounds.Right < editBounds.Left && editBounds.Top <= dateBounds.Top && editBounds.Bottom >= dateBounds.Bottom);
            var thoughtsAction = (Button)window.DetailView.FindName("OpenThoughtsButton");
            Assert.True(completionAction.MoveFocus(new TraversalRequest(FocusNavigationDirection.Next)));
            Assert.Same(thoughtsAction, Keyboard.FocusedElement);
            Assert.True(thoughtsAction.MoveFocus(new TraversalRequest(FocusNavigationDirection.Next)));
            Assert.Same(editRecord, Keyboard.FocusedElement);
            Assert.Contains(Descendants(latest).OfType<TextBlock>(), label => label.IsVisible && label.Text == "已评 1/4 项");
            Assert.Contains(Descendants(latest).OfType<Grid>(), grid => grid.Name == "DimensionScores" && grid.IsVisible);
            SaveSnapshot(window, "first-use-partial-rating.png");

            ClickVisible((Button)window.DetailView.FindName("PrimaryExperienceButton"));
            Assert.False(completionFeedback.IsVisible);
            readingDate.SelectedDate = new DateTime(2026, 10, 3);
            Assert.Null(allure.Score);
            ClickVisible(saveReading);
            DrainDispatcher(window.Dispatcher);
            var unrated = Assert.Single(library.Experiences.GetExperiencesAsync(work.Id).GetAwaiter().GetResult(),
                item => item.CompletedOn == new DateOnly(2026, 10, 3));
            Assert.Null(unrated.Allure);
            Assert.Null(unrated.Immersion);
            Assert.Null(unrated.Rationality);
            Assert.Null(unrated.Illumination);
            Assert.Null(unrated.Rank);

            ClickVisible((Button)window.DetailView.FindName("BackButton"));
            Assert.Equal(LibraryPageKind.Home, window.CurrentPage);
            var search = (TextBox)window.FindName("GlobalSearchBox");
            search.Text = work.Title;
            search.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(search), Environment.TickCount, Key.Enter)
            { RoutedEvent = Keyboard.KeyDownEvent });
            DrainDispatcher(window.Dispatcher);
            Assert.Equal(LibraryPageKind.Library, window.CurrentPage);
            var results = (ListBox)window.LibraryView.FindName("WorkList");
            Assert.True(results.IsVisible);
            results.SelectedItem = Assert.Single(results.Items.Cast<object>());
            DrainDispatcher(window.Dispatcher);
            Assert.Equal(work.Id, window.DetailView.Work?.Id);
            var workMenu = (Button)window.DetailView.FindName("WorkMenuButton");
            InteractWithDialog<AddWorkWindow>(window, () =>
            {
                ClickVisible(workMenu);
                Assert.True(workMenu.ContextMenu.IsOpen);
                var edit = Assert.IsType<MenuItem>(workMenu.ContextMenu.Items[0]);
                workMenu.ContextMenu.IsOpen = false;
                edit.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            }, dialog =>
            {
                ((TextBox)dialog.FindName("TitleBox")).Text = "初次使用的书（已补充）";
                ClickVisible((Button)dialog.FindName("AddButton"));
            });
            Assert.Equal("初次使用的书（已补充）", library.Works.GetWorkAsync(work.Id).GetAwaiter().GetResult()!.Title);
            Assert.Equal("初次使用的书（已补充）", window.DetailView.Work?.Title);

            ClickVisible((Button)window.DetailView.FindName("OpenThoughtsButton"));
            DrainDispatcher(window.Dispatcher);
            Assert.Equal(LibraryPageKind.WorkThoughts, window.CurrentPage);
            var originButton = (Button)window.WorkThoughtsView.FindName("EditOriginButton");
            InteractWithDialog<OriginWindow>(window, originButton, dialog =>
            {
                ((TextBox)dialog.FindName("OriginBox")).Text = "朋友推荐，于是翻开了这本书。";
                ClickVisible(Assert.Single(Descendants(dialog).OfType<Button>(), button => button.IsDefault));
            });
            InteractWithDialog<OriginWindow>(window, originButton, dialog =>
            {
                ((TextBox)dialog.FindName("OriginBox")).Text = "这段修改不保存。";
                ClickVisible(Assert.Single(Descendants(dialog).OfType<Button>(), button => button.IsCancel));
            });
            Assert.Equal("朋友推荐，于是翻开了这本书。", library.Thoughts.GetWorkThoughtsAsync(work.Id).GetAwaiter().GetResult()!.Origin);

            Button AddNoteButton() => Assert.Single(Descendants((FrameworkElement)window.WorkThoughtsView.FindName("WorkActions"))
                .OfType<Button>(), button => Equals(button.Content, "写随记"));
            const string originalNote = "  第一行想法\r\n第二行想法  ";
            InteractWithDialog<ThoughtNoteWindow>(window, AddNoteButton(), dialog =>
            {
                var content = (TextBox)dialog.FindName("ContentBox");
                content.Text = " \r\n ";
                Assert.False(((Button)dialog.FindName("SaveButton")).IsEnabled);
                content.Text = originalNote;
                ((TextBox)dialog.FindName("LocationBox")).Text = "第 12 页";
                ((DatePicker)dialog.FindName("LoggedOnPicker")).SelectedDate = new DateTime(2026, 10, 3);
                ClickVisible((Button)dialog.FindName("SaveButton"));
            });
            var saved = Assert.Single(library.Thoughts.GetWorkThoughtsAsync(work.Id).GetAwaiter().GetResult()!.Notes);
            Assert.Equal(originalNote, saved.Content);
            Assert.Equal("第 12 页", saved.Location);
            var noteList = (ItemsControl)window.WorkThoughtsView.FindName("NoteList");
            var editNote = Assert.Single(Descendants(noteList).OfType<Button>(), button => button.Tag is ThoughtNote note && note.Id == saved.Id);
            InteractWithDialog<ThoughtNoteWindow>(window, editNote, dialog =>
            {
                dialog.Width = 480;
                dialog.Height = 490;
                var content = (TextBox)dialog.FindName("ContentBox");
                content.Text = "补充后的随记。";
                var date = (DatePicker)dialog.FindName("LoggedOnPicker");
                date.Text = "invalid-date";
                var save = (Button)dialog.FindName("SaveButton");
                ClickVisible(save);
                Assert.True(dialog.IsVisible, "An invalid date must leave the editor open.");
                var validation = (TextBlock)dialog.FindName("ValidationText");
                Assert.Equal(Visibility.Visible, validation.Visibility);
                dialog.UpdateLayout();
                var body = (FrameworkElement)dialog.Content;
                var actions = Descendants(dialog).OfType<Button>().Where(button => button.IsVisible &&
                    (button.Name is "SaveButton" or "DeleteButton" || button.IsCancel)).ToArray();
                Assert.Equal(3, actions.Length);
                AssertNoOverlap(actions, body);
                foreach (var action in actions) AssertWithin(action, body);
                AssertWithin(content, body);
                AssertWithin(validation, body);
                SaveSnapshot(dialog, "thought-editor-compact-validation.png");
                date.SelectedDate = new DateTime(2026, 10, 4);
                ClickVisible(save);
            });
            var edited = Assert.Single(library.Thoughts.GetWorkThoughtsAsync(work.Id).GetAwaiter().GetResult()!.Notes);
            Assert.Equal(saved.Id, edited.Id);
            Assert.Equal("补充后的随记。", edited.Content);
            Assert.Equal(new DateOnly(2026, 10, 4), edited.LoggedOn);
            InteractWithDialog<ThoughtNoteWindow>(window, AddNoteButton(), dialog =>
            {
                ((TextBox)dialog.FindName("ContentBox")).Text = "取消这则新随记。";
                ClickVisible(Assert.Single(Descendants(dialog).OfType<Button>(), button => button.IsCancel));
            });
            Assert.Single(library.Thoughts.GetWorkThoughtsAsync(work.Id).GetAwaiter().GetResult()!.Notes);
        }
        finally
        {
            foreach (var owned in window.OwnedWindows.Cast<Window>().ToArray()) owned.Close();
            window.Close();
            context.DisposeAsync().AsTask().GetAwaiter().GetResult();
        }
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
            var thoughtsScroll = (ScrollViewer)window.WorkThoughtsView.FindName("DetailScroll");
            Assert.True(thoughtsScroll.ScrollableHeight > 300);
            thoughtsScroll.ScrollToVerticalOffset(300);
            window.UpdateLayout();
            var thoughtOffset = thoughtsScroll.VerticalOffset;
            var workButton = Assert.Single(Descendants((FrameworkElement)window.WorkThoughtsView.FindName("WorkActions"))
                .OfType<Button>(), button => Equals(button.Content, "作品详情"));
            ClickVisible(workButton);
            DrainDispatcher(window.Dispatcher);
            ClickVisible((Button)window.DetailView.FindName("BackButton"));
            DrainDispatcher(window.Dispatcher);
            Assert.Equal(LibraryPageKind.WorkThoughts, window.CurrentPage);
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

    private static void AssertHistoricalCompletionAndMonthTransition()
    {
        var context = TempDatabase.CreateAsync().GetAwaiter().GetResult();
        var library = new LibraryApplication(context.Database);
        var window = new MainWindow(library);
        AddExperienceWindow? dialog = null;
        try
        {
            var work = new MediaWork { Title = "history", Kind = "book" };
            context.Works.AddWorkAsync(work).GetAwaiter().GetResult();
            var active = new MediaExperience { WorkId = work.Id, StartedOn = new DateOnly(2026, 1, 1), Notes = "original note" };
            var undated = new MediaExperience { WorkId = work.Id, Notes = "undated note" };
            context.Experiences.AddExperienceAsync(active).GetAwaiter().GetResult();
            context.Experiences.AddExperienceAsync(undated).GetAwaiter().GetResult();
            context.SeedHistoricalProgressAsync(active.Id, new DateOnly(2026, 1, 2)).GetAwaiter().GetResult();
            var progress = context.Experiences.GetHistoricalProgressAsync(active.Id).GetAwaiter().GetResult();

            window.InitializeLibraryAsync().GetAwaiter().GetResult();
            window.OpenWorkAsync(work.Id).GetAwaiter().GetResult();
            Assert.Equal(2, window.DetailView.UnfinishedExperiences.Count);
            Assert.Empty(window.DetailView.CompletedExperiences);
            Assert.Equal(Visibility.Visible, ((FrameworkElement)window.DetailView.FindName("UnfinishedHistory")).Visibility);

            dialog = new AddExperienceWindow(work.Id, work.Kind, active, progress);
            Assert.Equal(Visibility.Visible, ((FrameworkElement)dialog.FindName("DeleteButton")).Visibility);
            Assert.Contains("2026-01-02", ((TextBlock)dialog.FindName("HistoricalProgressText")).Text);
            Assert.Equal(active.Notes, ((TextBox)dialog.FindName("NotesBox")).Text);
            ((DatePicker)dialog.FindName("CompletedOnPicker")).SelectedDate = new DateTime(2026, 1, 3);
            Exception? dialogFailure = null;
            dialog.Dispatcher.BeginInvoke(new Action(() =>
            {
                try { ((Button)dialog.FindName("SaveButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); }
                catch (Exception exception) { dialogFailure = exception; dialog.Close(); }
            }));
            Assert.True(dialog.ShowDialog());
            if (dialogFailure is not null) ExceptionDispatchInfo.Capture(dialogFailure).Throw();
            var completed = Assert.IsType<MediaExperience>(dialog.Experience);
            Assert.Equal(active.Id, completed.Id);
            Assert.Equal(active.StartedOn, completed.StartedOn);
            Assert.Equal(active.Notes, completed.Notes);
            context.Experiences.UpdateExperienceAsync(completed).GetAwaiter().GetResult();
            window.OpenWorkAsync(work.Id).GetAwaiter().GetResult();
            Assert.Equal(undated.Id, Assert.Single(window.DetailView.UnfinishedExperiences).Id);
            Assert.Equal(active.Id, Assert.Single(window.DetailView.CompletedExperiences).Experience.Id);

            var moving = new MediaWork { Title = "month transition", Kind = "book" };
            window.ApplyChangeAsync(library.AddWorkAsync(moving).GetAwaiter().GetResult()).GetAwaiter().GetResult();
            window.ApplyChangeAsync(library.SaveCompletionAsync(new MediaExperience
            {
                WorkId = moving.Id, CompletedOn = new DateOnly(2026, 9, 30)
            }, editing: false).GetAwaiter().GetResult()).GetAwaiter().GetResult();
            window.ShowLibrary();
            window.LibraryView.OpenMonth("2026-09");
            Assert.Equal(moving.Id, Assert.Single(window.LibraryView.ExpandedMonthWorks).Id);
            window.ApplyChangeAsync(library.SaveCompletionAsync(new MediaExperience
            {
                WorkId = moving.Id, CompletedOn = new DateOnly(2026, 10, 1)
            }, editing: false).GetAwaiter().GetResult()).GetAwaiter().GetResult();
            Assert.DoesNotContain(window.LibraryView.LibraryMonths, month => month.Key == "2026-09");
            Assert.Equal(moving.Id, Assert.Single(Assert.Single(window.LibraryView.LibraryMonths, month => month.Key == "2026-10").Works).Id);
            Assert.Empty(window.LibraryView.ExpandedMonthWorks);
            Assert.Null(window.LibraryView.Selection.ExpandedMonthKey);
        }
        finally
        {
            dialog?.Close();
            window.Close();
            context.DisposeAsync().AsTask().GetAwaiter().GetResult();
        }
    }

    private static void ClickVisible(Button button)
    {
        button.BringIntoView();
        button.UpdateLayout();
        Assert.True(button.IsVisible && button.IsEnabled, $"{button.Name}: {button.Content} must be available.");
        button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
    }

    private static void InteractWithDialog<TWindow>(Window owner, Button opener, Action<TWindow> interact) where TWindow : Window =>
        InteractWithDialog(owner, () => ClickVisible(opener), interact);

    private static void InteractWithDialog<TWindow>(Window owner, Action open, Action<TWindow> interact) where TWindow : Window
    {
        Exception? failure = null;
        var complete = false;
        var frame = new DispatcherFrame();
        var started = Environment.TickCount64;
        var timer = new DispatcherTimer(DispatcherPriority.ContextIdle) { Interval = TimeSpan.FromMilliseconds(20) };
        timer.Tick += (_, _) =>
        {
            var dialog = owner.OwnedWindows.OfType<TWindow>().SingleOrDefault();
            if (dialog is null && Environment.TickCount64 - started < 5000) return;
            timer.Stop();
            try
            {
                Assert.NotNull(dialog);
                Assert.True(dialog.IsVisible);
                dialog.UpdateLayout();
                interact(dialog);
                Assert.False(dialog.IsVisible, "The interaction must save or cancel the dialog.");
            }
            catch (Exception exception) { failure = exception; }
            finally
            {
                if (dialog?.IsVisible == true) dialog.Close();
                complete = true;
                frame.Continue = false;
            }
        };
        timer.Start();
        try
        {
            open();
            if (!complete) Dispatcher.PushFrame(frame);
            DrainDispatcher(owner.Dispatcher);
            owner.UpdateLayout();
        }
        finally { timer.Stop(); }
        if (failure is not null) ExceptionDispatchInfo.Capture(failure).Throw();
    }

    private static void AssertEditedRatingsAreSaved(AddExperienceWindow window)
    {
        Exception? failure = null;
        window.Dispatcher.BeginInvoke(DispatcherPriority.ContextIdle, new Action(() =>
        {
            try
            {
                Assert.True(((TextBox)Find(window, "NotesBox")).IsVisible);
                AssertRatingWheels(window, existingIllumination: 4);
                Assert.Equal("2.3 / 3.9", ((TextBlock)Find(window, "RankPreview")).Text);
                ((Button)Find(window, "SaveButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            }
            catch (Exception exception) { failure = exception; window.Close(); }
        }));
        var saved = window.ShowDialog();
        if (failure is not null) ExceptionDispatchInfo.Capture(failure).Throw();
        Assert.True(saved);
        var experience = Assert.IsType<MediaExperience>(window.Experience);
        Assert.Equal(3, experience.Allure);
        Assert.Equal(1, experience.Immersion);
        Assert.Equal(4, experience.Rationality);
        Assert.Equal(2, experience.Illumination);
        Assert.Equal("保留原记录的感想", experience.Notes);
        Assert.Equal(new DateOnly(2026, 8, 29), experience.CompletedOn);
    }

    private static void AssertRatingWheels(FrameworkElement surface, int? existingIllumination)
    {
        foreach (var (name, rating, maximum) in new[] { ("AllureWheel", 3, 3), ("ImmersionWheel", 1, 5), ("RationalityWheel", 4, 5), ("IlluminationWheel", 2, 5) })
        {
            var wheel = Assert.IsType<RatingWheel>(surface.FindName(name));
            wheel.BringIntoView();
            surface.UpdateLayout();
            DrainDispatcher(surface.Dispatcher);
            Assert.True(wheel.IsLoaded);
            Assert.True(wheel.Focus(), $"{name} must accept keyboard focus before input.");
            Assert.True(wheel.IsKeyboardFocusWithin);
            Assert.Equal(name == "IlluminationWheel" ? existingIllumination : null, wheel.Score);
            Assert.Equal(0, wheel.Minimum);
            Assert.Equal(maximum, wheel.Maximum);
            PressKey(wheel, Key.End);
            PressKey(wheel, Key.Up);
            Assert.Equal(maximum, wheel.Score);
            PressKey(wheel, Key.Delete);
            PressKey(wheel, Key.Down);
            Assert.Null(wheel.Score);
            var scrollStep = new MouseWheelEventArgs(Mouse.PrimaryDevice, Environment.TickCount, -120)
                { RoutedEvent = Mouse.MouseWheelEvent };
            wheel.RaiseEvent(scrollStep);
            Assert.True(scrollStep.Handled);
            Assert.Equal(1, wheel.Score);
            for (var step = 1; step < rating; step++) PressKey(wheel, Key.Up);
            Assert.Equal(rating, wheel.Score);
        }
    }

    private static void PressKey(RatingWheel wheel, Key key)
    {
        // Exercise WPF's keyboard handlers without requiring foreground desktop input.
        var input = new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(wheel), Environment.TickCount, key)
        { RoutedEvent = Keyboard.KeyDownEvent };
        wheel.RaiseEvent(input);
    }

    private static void DrainDispatcher(Dispatcher dispatcher)
    {
        var frame = new DispatcherFrame();
        dispatcher.BeginInvoke(DispatcherPriority.ContextIdle, new Action(() => frame.Continue = false));
        Dispatcher.PushFrame(frame);
    }

    private static void AssertExplicitWorkSelection(TempDatabase context)
    {
        var book = new MediaWork { Title = "existing-book", Kind = "book" };
        var screen = new MediaWork { Title = "new-screen", Kind = "screen" };
        context.Works.AddWorkAsync(book).GetAwaiter().GetResult();
        context.Works.AddWorkAsync(screen).GetAwaiter().GetResult();
        var library = new LibraryApplication(context.Database);
        var window = new MainWindow(library);
        try
        {
            window.InitializeLibraryAsync().GetAwaiter().GetResult();
            foreach (var (kind, target) in new[] { ("book", screen), ("screen", book), ("book", book) })
            {
                window.LibraryView.SetFilter(kind, "");
                window.OpenWorkAsync(target.Id).GetAwaiter().GetResult();
                Assert.Equal(target.Id, window.DetailView.Work!.Id);
                Assert.Equal(target.Title, ((TextBlock)Find(window, "DetailTitleText")).Text);
                Assert.Equal(kind, window.LibraryView.Selection.Kind);
            }
            var experience = new MediaExperience { WorkId = book.Id, CompletedOn = new DateOnly(2026, 10, 1),
                Allure = 3, Immersion = 5, Rationality = 5, Illumination = 5 };
            window.ApplyChangeAsync(library.SaveCompletionAsync(experience, editing: false).GetAwaiter().GetResult()).GetAwaiter().GetResult();
            Assert.Equal(book.Id, window.DetailView.Work!.Id);
            Assert.Single(window.DetailView.CompletedExperiences);
            Assert.Equal("1", ((TextBlock)Find(window, "DashboardBookCountText")).Text);
            Assert.Equal("0", ((TextBlock)Find(window, "DashboardScreenCountText")).Text);
            Assert.Equal(book.Id, Assert.Single(window.HomeView.DashboardTopBooks).WorkId);
            window.ApplyChangeAsync(library.DeleteWorkAsync(screen.Id).GetAwaiter().GetResult()).GetAwaiter().GetResult();
            Assert.Equal(book.Id, window.DetailView.Work.Id);
            window.ShowLibrary();
            Assert.Equal(LibraryPageKind.Library, window.CurrentPage);
            Assert.Null(window.DetailView.Work);
            window.ShowHome();
            Assert.Equal(LibraryPageKind.Home, window.CurrentPage);
        }
        finally { window.Close(); }
    }

    private static void AssertNavigationAndAdaptiveLayout(TempDatabase context)
    {
        var works = Enumerable.Range(1, 32).Select(index => new MediaWork
            { Title = $"navigation-{index:00}", Kind = "book", Subtitle = index == 1 ? "康熙废储与正史虚构" : null,
              Author = index == 1 ? "孙立天" : null }).ToArray();
        foreach (var work in works)
        {
            context.Works.AddWorkAsync(work).GetAwaiter().GetResult();
            context.Experiences.AddExperienceAsync(new MediaExperience
            {
                WorkId = work.Id, CompletedOn = new DateOnly(2026, 9, 20),
                Allure = 3, Immersion = 4, Rationality = 5, Illumination = 4
            }).GetAwaiter().GetResult();
        }
        // Exercise motion with an actual cover, and navigation without one.
        var imagePath = Path.Combine(context.Root, "cover-save.png");
        context.Covers.AddCoversAsync(works[0].Id, new[] { imagePath }).GetAwaiter().GetResult();
        var window = new MainWindow(new LibraryApplication(context.Database));
        try
        {
            window.InitializeLibraryAsync().GetAwaiter().GetResult();
            window.Show();
            window.Width = 1280; window.Height = 800;
            window.ShowHome();
            var search = (TextBox)Find(window, "GlobalSearchBox");
            search.Text = "navigation";
            search.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(search),
                Environment.TickCount, Key.Enter) { RoutedEvent = Keyboard.KeyDownEvent });
            window.UpdateLayout();
            Assert.Equal(LibraryPageKind.Library, window.CurrentPage);
            Assert.Equal("navigation", window.LibraryView.Selection.Query);
            Assert.Equal("all", window.LibraryView.Selection.Kind);
            Assert.Equal(works.Select(work => work.Id).Order(), window.LibraryView.VisibleWorks.Select(work => work.Id).Order());
            Assert.True(search.IsKeyboardFocused);
            window.LibraryView.SetFilter("book", "navigation");
            window.LibraryView.OpenMonth("2026-09");
            window.UpdateLayout();
            var cover = Descendants(window.LibraryView).OfType<Image>().Single(image =>
                image.IsVisible && image.Name == "ShelfCover" && image.DataContext is WorkCard card && card.Id == works[0].Id);
            var coverDeadline = System.Diagnostics.Stopwatch.StartNew();
            while (cover.Source is null && coverDeadline.Elapsed < TimeSpan.FromSeconds(3))
            {
                DrainDispatcher(window.Dispatcher);
                Thread.Sleep(5);
            }
            Assert.NotNull(cover.Source);
            window.OpenWorkAsync(works[0].Id).GetAwaiter().GetResult();
            var transitionLayer = (Canvas)window.FindName("CoverTransitionLayer");
            if (SystemParameters.ClientAreaAnimation)
            {
                var movingCover = Assert.IsType<Image>(Assert.Single(transitionLayer.Children.Cast<UIElement>()));
                Assert.IsType<TransformGroup>(movingCover.RenderTransform);
                Assert.False(DependencyPropertyHelper.GetValueSource(movingCover, FrameworkElement.WidthProperty).IsAnimated);
                Assert.False(DependencyPropertyHelper.GetValueSource(movingCover, FrameworkElement.HeightProperty).IsAnimated);
            }
            SettleAnimations();
            Assert.Empty(transitionLayer.Children.Cast<UIElement>());
            AssertScrollAccess((ScrollViewer)Find(window, "DetailScroll"));
            Assert.NotNull(window.DetailView.CoverImageSource);
            Assert.True(System.Windows.Controls.Primitives.Selector.GetIsSelected((Button)Find(window, "LibraryButton")));
            Assert.Contains("2026", ((Button)Find(window, "BackButton")).Content.ToString());
            window.GoBack();
            Assert.Equal(LibraryPageKind.Library, window.CurrentPage);
            Assert.Equal("2026-09", window.LibraryView.Selection.ExpandedMonthKey);
            Assert.Equal("navigation", window.LibraryView.Selection.Query);
            Assert.Equal("book", window.LibraryView.Selection.Kind);
            var list = (ListBox)Find(window, "WorkList");
            Assert.Null(list.SelectedItem);
            window.UpdateLayout();
            var scroll = Descendants(list).OfType<ScrollViewer>().Single();
            Assert.InRange(scroll.ScrollableHeight, 0, 1);
            Assert.True(window.LibraryView.PageCount > 1);
            window.LibraryView.SetPage(window.LibraryView.PageCount - 1);
            window.UpdateLayout();
            var pageIndex = window.LibraryView.PageIndex;
            var pageWork = window.LibraryView.PageWorks[^1];
            window.OpenWorkAsync(pageWork.Id).GetAwaiter().GetResult();
            window.GoBack(); window.UpdateLayout();
            DrainDispatcher(window.Dispatcher);
            Assert.Equal(pageIndex, window.LibraryView.PageIndex);
            Assert.True(Descendants(list).OfType<ListBoxItem>().Any(item =>
                item.DataContext is WorkCard card && card.Id == pageWork.Id && item.IsKeyboardFocusWithin),
                "Returning from a work should restore focus to that work in its library group.");

            window.OpenWorkAsync(works[0].Id).GetAwaiter().GetResult();
            window.Width = 980; window.Height = 640; window.UpdateLayout();
            AssertDetailActions(window);
            SettleAnimations();
            var compactDetailScroll = (ScrollViewer)Find(window, "DetailScroll");
            Assert.InRange(compactDetailScroll.ScrollableHeight, 0, 1);
            AssertWithin((FrameworkElement)Find(window, "SummarySurface"), compactDetailScroll);
            SaveSnapshot(window, "navigation-detail-compact.png");
            window.Width = 1400; window.Height = 900; window.UpdateLayout();
            AssertDetailActions(window);
            SettleAnimations();
            SaveSnapshot(window, "navigation-detail-wide.png");
            window.ShowHome();
            window.OpenWorkAsync(works[1].Id).GetAwaiter().GetResult();
            Assert.Equal("返回首页", ((Button)Find(window, "BackButton")).Content);
            Assert.True(System.Windows.Controls.Primitives.Selector.GetIsSelected((Button)Find(window, "HomeButton")));
            window.GoBack();
            Assert.Equal(LibraryPageKind.Home, window.CurrentPage);
        }
        finally { window.Close(); }

        var dialog = new AddExperienceWindow(works[0].Id, "book", new MediaExperience { WorkId = works[0].Id, CompletedOn = new DateOnly(2026, 9, 20) });
        try
        {
            dialog.Show(); dialog.Width = 920; dialog.Height = 650; dialog.UpdateLayout();
            var rating = (FrameworkElement)dialog.FindName("RatingSection");
            var notes = (FrameworkElement)dialog.FindName("NotesSection");
            Assert.Equal(2, Grid.GetColumn(rating));
            var viewport = (ScrollViewer)dialog.FindName("FormScroll");
            var bounds = notes.TransformToAncestor(viewport).TransformBounds(new Rect(notes.RenderSize));
            Assert.True(bounds.Bottom <= viewport.ActualHeight + 1, $"Summary must be visible: bottom={bounds.Bottom}, viewport={viewport.ActualHeight}");
            ((TextBox)dialog.FindName("NotesBox")).Text = "保留这一次的总结";
            ((RatingWheel)dialog.FindName("AllureWheel")).Value = 3;
            SaveSnapshot(dialog, "completion-wide.png");
            dialog.Width = 580; dialog.Height = 600; dialog.UpdateLayout();
            Assert.Equal(0, Grid.GetColumn(rating));
            Assert.Equal(1, Grid.GetRow(rating));
            Assert.Equal("保留这一次的总结", ((TextBox)dialog.FindName("NotesBox")).Text);
            Assert.Equal(3, ((RatingWheel)dialog.FindName("AllureWheel")).Score);
            Assert.True(((Button)dialog.FindName("SaveButton")).IsVisible);
            SaveSnapshot(dialog, "completion-narrow.png");
        }
        finally { dialog.Close(); }
    }

    private static void SettleAnimations()
    {
        var frame = new DispatcherFrame();
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(350) };
        timer.Tick += (_, _) => { timer.Stop(); frame.Continue = false; };
        timer.Start();
        Dispatcher.PushFrame(frame);
    }

    private static void AssertCoverSaveFinishesBeforeClosing(TempDatabase context, Application application)
    {
        var work = new MediaWork { Title = "cover-save-close", Kind = "book" };
        context.Works.AddWorkAsync(work).GetAwaiter().GetResult();
        var imagePath = Path.Combine(context.Root, "cover-save.png");
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(BitmapSource.Create(1, 1, 96, 96,
            PixelFormats.Bgr24, null, new byte[] { 0, 0, 0 }, 3)));
        using (var output = File.Create(imagePath)) encoder.Save(output);

        var window = new ManageCoversWindow(context.Covers, work);
        var previousContext = SynchronizationContext.Current;
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(application.Dispatcher));
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var execute = typeof(ManageCoversWindow).GetMethod("ExecuteAndReloadAsync",
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!;
        try
        {
            window.Show();
            Func<Task> save = async () =>
            {
                await release.Task;
                await context.Covers.AddCoversAsync(work.Id, new[] { imagePath });
            };
            var operation = (Task)execute.Invoke(window, new object[] { save, "save failed" })!;
            Assert.False(window.IsEnabled);
            window.Close();
            Assert.True(window.IsVisible);
            Assert.False(window.HasChanges);

            var secondActionRan = false;
            Func<Task> secondAction = () => { secondActionRan = true; return Task.CompletedTask; };
            ((Task)execute.Invoke(window, new object[] { secondAction, "save failed" })!).GetAwaiter().GetResult();
            Assert.False(secondActionRan);

            release.SetResult();
            var frame = new DispatcherFrame();
            var timeout = new DispatcherTimer { Interval = TimeSpan.FromSeconds(10) };
            timeout.Tick += (_, _) => frame.Continue = false;
            timeout.Start();
            _ = operation.ContinueWith(_ => application.Dispatcher.BeginInvoke(new Action(() => frame.Continue = false)));
            Dispatcher.PushFrame(frame);
            timeout.Stop();
            Assert.True(operation.IsCompleted);
            operation.GetAwaiter().GetResult();
            Assert.True(window.HasChanges);
            Assert.True(window.IsEnabled);
            Assert.Single(window.Covers);
            Assert.Single(context.Covers.GetCoversAsync(work.Id).GetAwaiter().GetResult());
            AssertCoverPreviewKeyboardNavigation(window);
            window.Close();
            Assert.False(window.IsVisible);
        }
        finally
        {
            release.TrySetResult();
            window.Close();
            SynchronizationContext.SetSynchronizationContext(previousContext);
        }
    }

    private static void AssertCoverPreviewKeyboardNavigation(ManageCoversWindow window)
    {
        window.UpdateLayout();
        var previewButton = Assert.Single(Descendants(window).OfType<Button>(),
            button => System.Windows.Automation.AutomationProperties.GetName(button) == "查看封面大图");
        var overlay = Assert.IsType<Grid>(Find(window, "PreviewOverlay"));
        var gallery = Assert.IsType<Grid>(Find(window, "GalleryBody"));
        var closeButton = Assert.IsAssignableFrom<Button>(Find(window, "ClosePreviewButton"));
        var image = Assert.IsType<Image>(Find(window, "PreviewImage"));
        Assert.True(previewButton.Focus());
        Assert.Same(previewButton, Keyboard.FocusedElement);
        SaveSnapshot(window, "cover-gallery-populated.png");

        previewButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        window.UpdateLayout();
        Assert.Equal(Visibility.Visible, overlay.Visibility);
        Assert.False(gallery.IsEnabled);
        Assert.NotNull(image.Source);
        Assert.Same(closeButton, Keyboard.FocusedElement);
        SaveSnapshot(window, "cover-preview.png");

        var escape = new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(closeButton), Environment.TickCount, Key.Escape)
        { RoutedEvent = Keyboard.PreviewKeyDownEvent };
        closeButton.RaiseEvent(escape);
        window.UpdateLayout();
        Assert.True(escape.Handled);
        Assert.Equal(Visibility.Collapsed, overlay.Visibility);
        Assert.True(gallery.IsEnabled);
        Assert.Null(image.Source);
        Assert.Same(previewButton, Keyboard.FocusedElement);
    }

    private static void AssertCoverLoadFailure(TempDatabase context, Application application)
    {
        using var connection = new Microsoft.Data.Sqlite.SqliteConnection(context.Database.ConnectionString);
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "ALTER TABLE work_covers RENAME TO unavailable_covers;";
        command.ExecuteNonQuery();
        var window = new ManageCoversWindow(context.Covers, new MediaWork { Title = "load-failure", Kind = "book" });
        var previousContext = SynchronizationContext.Current;
        Exception? unhandled = null;
        DispatcherUnhandledExceptionEventHandler handler = (_, e) => { unhandled = e.Exception; e.Handled = true; };
        application.DispatcherUnhandledException += handler;
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(application.Dispatcher));
        try
        {
            window.RaiseEvent(new RoutedEventArgs(FrameworkElement.LoadedEvent));
            var frame = new DispatcherFrame();
            application.Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, new Action(() => frame.Continue = false));
            Dispatcher.PushFrame(frame);
            Assert.Null(unhandled);
            var loadError = (TextBlock)Find(window, "CoverLoadError");
            Assert.Equal(Visibility.Visible, loadError.Visibility);
            Assert.StartsWith("无法加载封面：", loadError.Text);
            Assert.Equal(Visibility.Collapsed, ((FrameworkElement)Find(window, "EmptyState")).Visibility);
            Assert.Equal(Visibility.Collapsed, ((FrameworkElement)Find(window, "CoverScroll")).Visibility);

            command.CommandText = "ALTER TABLE unavailable_covers RENAME TO work_covers;";
            command.ExecuteNonQuery();
            window.RaiseEvent(new RoutedEventArgs(FrameworkElement.LoadedEvent));
            Assert.Equal(Visibility.Visible, ((FrameworkElement)Find(window, "EmptyState")).Visibility);
            Assert.Equal(Visibility.Collapsed, loadError.Visibility);
        }
        finally
        {
            application.DispatcherUnhandledException -= handler;
            SynchronizationContext.SetSynchronizationContext(previousContext);
            window.Close();
        }
    }

    private static void AssertDashboardLayout(MainWindow window, string coverPath)
    {
        var samples = Enumerable.Range(1, 6).Select(index => new DashboardShowcaseItem
        {
            WorkId = index.ToString(),
            Title = index is 3 or 6 ? "一部标题很长的作品，封面与标题仍应可以辨认和打开" : $"收藏作品 {index}",
            Kind = index <= 3 ? "book" : "screen",
            Author = "示例作者",
            PrimaryCoverPath = coverPath,
            AggregateRank = 3.5,
            RatingCount = 2,
            CompletionCount = 2,
            FirstCompletedOn = new DateOnly(2026, 1, index),
            LatestCompletedOn = new DateOnly(2026, 8, index)
        }).ToArray();
        void Populate(Yiye.Views.DashboardView target)
        {
            var works = samples.Select(item => new MediaWork
            {
                Id = item.WorkId, Title = item.Title, Kind = item.Kind,
                ExperienceCount = item.CompletionCount, RatedExperienceCount = item.RatingCount
            }).Append(new MediaWork { Id = "unread", Title = "尚未读完的书", Kind = "book" }).ToArray();
            target.Render(works, new DashboardShowcase
            {
                CompletedWorks = samples,
                TopAuthors = Enumerable.Range(1, 8).Select(index => new DashboardAuthorRank
                {
                    Position = index,
                    Author = new[] { "示例作者", "加西亚·马尔克斯", "Jane Austen", "村上春树", "林晓光", "波伏瓦", "鲁迅", "毛姆" }[index - 1],
                    WorkCount = index == 1 ? 3 : 2, RatingCount = 3, Score = index == 3 ? 4.2 : 4.8 - index * 0.3
                }).ToArray()
            });
            Assert.Equal("3", ((TextBlock)target.FindName("DashboardBookCountText")).Text);
            Assert.Equal("3", ((TextBlock)target.FindName("DashboardScreenCountText")).Text);
            var statistics = (FrameworkElement)target.FindName("DashboardCollectionHeader");
            Assert.Equal(Visibility.Visible, statistics.Visibility);
            Assert.Equal($"书籍 {0.5:P0}  影视 {0.5:P0}", statistics.ToolTip);
        }

        // The isolated view verifies requests without routing synthetic IDs to a database.
        var view = new Yiye.Views.DashboardView();
        view.Render([new MediaWork { Id = "unread", Title = "尚未读完的书", Kind = "book" }],
            new DashboardShowcase { CompletedWorks = [], TopAuthors = [] });
        Assert.Equal(Visibility.Collapsed, ((FrameworkElement)view.FindName("DashboardCollectionHeader")).Visibility);
        Assert.Equal(Visibility.Collapsed, ((FrameworkElement)view.FindName("DashboardColumns")).Visibility);
        Assert.Equal(Visibility.Visible, ((FrameworkElement)view.FindName("DashboardRecentEmptyState")).Visibility);
        Populate(view);
        var requestedWorks = new List<string>();
        view.WorkRequested += requestedWorks.Add;
        var panel = (FrameworkElement)view.FindName("DashboardShowcasePanel");
        foreach (var width in new[] { 1100d, 850d, 600d })
        {
            for (var pass = 0; pass < 2; pass++)
            {
                panel.Measure(new Size(width, double.PositiveInfinity));
                panel.Arrange(new Rect(0, 0, width, panel.DesiredSize.Height));
                panel.UpdateLayout();
            }
            var recent = (ItemsControl)view.FindName("RecentWorkPicker");
            Assert.Equal(samples.Length, recent.Items.Count);
            var recentButtons = Descendants(recent).OfType<Button>().Where(button => button.Tag is ShowcaseCard).ToArray();
            Assert.Equal(samples.OrderByDescending(item => item.LatestCompletedOn).Select(item => item.WorkId), recentButtons.Select(button => ((ShowcaseCard)button.Tag).WorkId));
            AssertNoOverlap(recentButtons, recent);
            foreach (var button in recentButtons)
            {
                AssertWithin(button, recent);
                var work = Assert.IsType<ShowcaseCard>(button.Tag);
                Assert.Equal(work.Title, button.ToolTip);
                Assert.Equal(work.Title, System.Windows.Automation.AutomationProperties.GetName(button));
                var title = Assert.Single(Descendants(button).OfType<TextBlock>(), text => text.Name == "RecentTitle");
                Assert.Equal(work.Title, title.Text);
                AssertWithin(title, button);
                var date = Assert.Single(Descendants(button).OfType<TextBlock>(), text => text.Name == "RecentCompletionDate");
                var completedOn = samples.Single(sample => sample.WorkId == work.WorkId).LatestCompletedOn;
                Assert.Equal($"{completedOn.Month}月{completedOn.Day}日", date.Text);
                AssertNoOverlap([title, date], button);
                AssertWithin(date, button);
                var image = Assert.Single(Descendants(button).OfType<Image>(), image => image.Name == "RecentCoverImage");
                Assert.Equal(coverPath, ShelfCoverLoading.GetPath(image));
                Assert.Null(image.Source);
                Assert.True(ShelfCoverLoading.GetIsPending(image));
            }
            var recentCovers = recentButtons.Select(button =>
                Assert.Single(Descendants(button).OfType<Viewbox>(), cover => cover.Name == "RecentCoverSize")
            ).Select(cover => cover.TransformToAncestor(recent).TransformBounds(new Rect(cover.RenderSize))).ToArray();
            Assert.All(recentCovers.Skip(1), cover => Assert.True(recentCovers[0].Height > cover.Height));
            FrameworkElement TimelinePart(Button button, string name) =>
                Assert.Single(Descendants(button).OfType<FrameworkElement>(), element => element.Name == name);
            Rect RecentBounds(FrameworkElement element) =>
                element.TransformToAncestor(recent).TransformBounds(new Rect(element.RenderSize));
            var dots = recentButtons.Select(button => RecentBounds(TimelinePart(button, "RecentTimelineDot"))).ToArray();
            for (var index = 0; index < dots.Length; index++)
            {
                Assert.InRange(Math.Abs(dots[index].Left + dots[index].Width / 2 -
                                        (recentCovers[index].Left + recentCovers[index].Width / 2)), 0, 1);
                Assert.InRange(Math.Abs(dots[index].Top + dots[index].Height / 2 -
                                        (dots[0].Top + dots[0].Height / 2)), 0, 1);
                var before = TimelinePart(recentButtons[index], "RecentTimelineBefore");
                var after = TimelinePart(recentButtons[index], "RecentTimelineAfter");
                Assert.Equal(index == 0 ? Visibility.Hidden : Visibility.Visible, before.Visibility);
                Assert.Equal(index == dots.Length - 1 ? Visibility.Hidden : Visibility.Visible, after.Visibility);
                if (index + 1 < dots.Length)
                {
                    var nextBefore = TimelinePart(recentButtons[index + 1], "RecentTimelineBefore");
                    Assert.InRange(Math.Abs(RecentBounds(after).Right - RecentBounds(nextBefore).Left), 0, 1);
                }
            }
            var rightmostCover = recentCovers.MaxBy(cover => cover.Right);
            var rightMargin = recent.ActualWidth - rightmostCover.Right;
            Assert.True(rightMargin <= recentCovers[0].Left + rightmostCover.Width);
            Assert.All(recentCovers.Skip(1), cover => Assert.InRange(cover.Bottom - recentCovers[0].Bottom, -1, 1));
            var groups = new[] { "DashboardBookRanking", "DashboardScreenRanking", "DashboardAuthorRanking" }
                .Select(name => (FrameworkElement)view.FindName(name)).ToArray();
            AssertDashboardRankingLayout(panel, groups, sideBySide: width >= 780);
            if (width >= 780)
            {
                Rect DashboardBounds(string name)
                {
                    var element = (FrameworkElement)view.FindName(name);
                    return element.TransformToAncestor(panel).TransformBounds(new Rect(element.RenderSize));
                }
                var headingBounds = DashboardBounds("BookHeading");
                var bookBounds = DashboardBounds("BookRanks");
                foreach (var (otherHeading, otherContent) in new[] { ("ScreenHeading", "ScreenRanks"), ("AuthorHeadingPanel", "AuthorRankContent") })
                {
                    Assert.InRange(Math.Abs(DashboardBounds(otherHeading).Top - headingBounds.Top), 0, 1);
                    var contentBounds = DashboardBounds(otherContent);
                    Assert.InRange(Math.Abs(contentBounds.Top - bookBounds.Top), 0, 1);
                    Assert.InRange(Math.Abs(contentBounds.Bottom - bookBounds.Bottom), 0, 1);
                }
            }
            foreach (var name in new[] { "DashboardBookRanking", "DashboardScreenRanking" })
            {
                var ranking = (FrameworkElement)view.FindName(name);
                var buttons = Descendants(ranking).OfType<Button>().Where(button => button.Tag is ShowcaseCard).ToArray();
                Assert.Equal(3, buttons.Length);
                AssertNoOverlap(buttons, ranking);
                Assert.All(buttons, button => AssertWithin(button, ranking));
            }
            AssertDashboardRankingVisuals(view, checkTextBounds: width >= 850);
            Assert.Empty(Descendants(panel).OfType<Expander>());
            var shelf = (FrameworkElement)view.FindName("DashboardShelf");
            var statistics = (FrameworkElement)view.FindName("DashboardCollectionHeader");
            var heading = (FrameworkElement)view.FindName("RecentHeading");
            AssertWithin(shelf, panel);
            AssertWithin(statistics, shelf);
            AssertNoOverlap([heading, statistics, recent], shelf);
            foreach (var button in Descendants(panel).OfType<Button>().Where(button => button.ActualHeight > 0 && button.Tag is ShowcaseCard))
            {
                Assert.True(button.IsEnabled && button.Focusable);
                requestedWorks.Clear();
                button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Assert.Equal(((ShowcaseCard)button.Tag).WorkId, Assert.Single(requestedWorks));
            }
            SaveSnapshot(panel, $"dashboard-showcase-{width:0}.png");
        }

        var bookRule = (Border)view.FindName("DashboardBookRule");
        var screenRule = (System.Windows.Shapes.Line)view.FindName("DashboardScreenRule");
        var bookFallback = bookRule.Background;
        var screenFallback = screenRule.Stroke;
        var recentCoversForAccent = Descendants((ItemsControl)view.FindName("RecentWorkPicker"))
            .OfType<FoilCover>().Where(cover => cover.Name == "RecentCoverImage").ToArray();
        var bookCover = recentCoversForAccent.First(cover => ((ShowcaseCard)cover.DataContext).Kind == "book");
        var screenCover = recentCoversForAccent.First(cover => ((ShowcaseCard)cover.DataContext).Kind == "screen");
        bookCover.Source = BitmapSource.Create(2, 2, 96, 96, PixelFormats.Bgr24, null,
            new byte[] { 49, 68, 211, 49, 68, 211, 49, 68, 211, 49, 68, 211 }, 6);
        screenCover.Source = BitmapSource.Create(2, 2, 96, 96, PixelFormats.Bgr24, null,
            new byte[] { 58, 159, 32, 58, 159, 32, 58, 159, 32, 58, 159, 32 }, 6);
        var bookAccent = Assert.IsType<SolidColorBrush>(bookRule.Background).Color;
        var screenAccent = Assert.IsType<SolidColorBrush>(screenRule.Stroke).Color;
        Assert.True(bookAccent.R > bookAccent.G);
        Assert.True(screenAccent.G > screenAccent.R);
        Assert.NotSame(bookFallback, bookRule.Background);
        Assert.NotSame(screenFallback, screenRule.Stroke);
        bookCover.Source = screenCover.Source = null;
        Assert.Same(bookFallback, bookRule.Background);
        Assert.Same(screenFallback, screenRule.Stroke);

        AssertAuthorShelfLayouts(view, samples);

        var missingCover = new DashboardShowcaseItem
        {
            WorkId = "missing-cover", Title = "没有封面的书", Kind = "book",
            CompletionCount = 1, RatingCount = 1, AggregateRank = 2.4,
            Author = "缺图作者",
            LatestCompletedOn = new DateOnly(2026, 10, 1)
        };
        view.Render([new MediaWork { Id = missingCover.WorkId, Title = missingCover.Title, Kind = "book" }],
            new DashboardShowcase
            {
                CompletedWorks = [missingCover],
                TopAuthors = [new DashboardAuthorRank { Position = 1, Author = "缺图作者", WorkCount = 1, RatingCount = 1, Score = 3.1 }]
            });
        panel.Measure(new Size(850, double.PositiveInfinity));
        panel.Arrange(new Rect(0, 0, 850, panel.DesiredSize.Height));
        panel.UpdateLayout();
        Assert.Null(Assert.Single(Descendants(panel).OfType<Image>(), image => image.Name == "RecentCoverImage").Source);
        var placeholder = Assert.Single(Descendants(panel).OfType<Border>(), border => border.Name == "RecentPlaceholder");
        Assert.Equal(Visibility.Visible, placeholder.Visibility);
        var placeholderTitle = Assert.Single(Descendants(placeholder).OfType<TextBlock>(), text => text.Name == "RecentPlaceholderTitle");
        Assert.Equal(missingCover.Title, placeholderTitle.Text.Replace("\u2060", string.Empty));
        Assert.Equal(missingCover.Title, AutomationProperties.GetName(placeholderTitle));
        var titleRun = Assert.IsType<Run>(placeholderTitle.Inlines.FirstInline);
        var penultimate = titleRun.ContentStart.GetPositionAtOffset(titleRun.Text.Length - 3)!
            .GetCharacterRect(LogicalDirection.Forward);
        var last = titleRun.ContentStart.GetPositionAtOffset(titleRun.Text.Length - 1)!
            .GetCharacterRect(LogicalDirection.Forward);
        Assert.False(penultimate.IsEmpty || last.IsEmpty);
        Assert.Equal(penultimate.Top, last.Top, precision: 2);
        AssertWithin(placeholderTitle, placeholder);
        var track = Descendants(panel).OfType<Border>().Where(border => border.Name is "RecentTimelineBefore" or "RecentTimelineAfter").ToArray();
        Assert.Equal(2, track.Length);
        Assert.All(track, segment => Assert.Equal(Visibility.Hidden, segment.Visibility));
        Assert.Equal(Visibility.Collapsed, ((FrameworkElement)view.FindName("DashboardScreenRanking")).Visibility);
        var bookRanks = (ItemsControl)view.FindName("BookRanks");
        Assert.Null(Assert.Single(Descendants(bookRanks).OfType<Image>(), image => image.Name == "RankCoverImage").Source);
        Assert.Equal(Visibility.Visible, Assert.Single(Descendants(bookRanks).OfType<Border>(), border => border.Name == "RankPlaceholder").Visibility);
        var missingCoverAction = Assert.Single(Descendants(bookRanks).OfType<Button>(), button => button.Name == "RankAction");
        requestedWorks.Clear();
        missingCoverAction.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Assert.Equal(missingCover.WorkId, Assert.Single(requestedWorks));
        SaveSnapshot(panel, "dashboard-missing-cover.png");
        Assert.Single(AssertAuthorShelfVisuals(view));

        Populate(window.HomeView);
        ((FrameworkElement)Find(window, "DashboardHero")).Visibility = Visibility.Collapsed;
        ((FrameworkElement)Find(window, "DashboardCollectionHeader")).Visibility = Visibility.Visible;
        var scroll = (ScrollViewer)Find(window, "DashboardScroll");
        var root = (Grid)window.Content;
        window.Content = null;
        root.DataContext = window;
        root.Resources = window.Resources;
        foreach (var height in new[] { 800d, 768d, 640d, 800d })
        {
            scroll.Visibility = Visibility.Visible;
            root.Measure(new Size(1280, height));
            root.Arrange(new Rect(0, 0, 1280, height));
            root.UpdateLayout();
            AssertScrollAccess(scroll);
            if (height >= 768)
                Assert.InRange(scroll.ScrollableHeight, 0, 1);
            AssertWithin((Button)Find(window, "GlobalAddWorkButton"), root);
            AssertWithin((TextBox)Find(window, "GlobalSearchBox"), root);
        }
        foreach (var width in new[] { 1092d, 1096d, 1100d, 1096d, 1280d })
        {
            root.Measure(new Size(width, 800));
            root.Arrange(new Rect(0, 0, width, 800));
            root.UpdateLayout();
            var density = window.HomeView.Tag;
            for (var pass = 0; pass < 3; pass++)
            {
                root.InvalidateMeasure();
                root.Measure(new Size(width, 800));
                root.Arrange(new Rect(0, 0, width, 800));
                root.UpdateLayout();
                Assert.Equal(density, window.HomeView.Tag);
            }
            Assert.InRange(scroll.ScrollableHeight, 0, 1);
        }
        SaveSnapshot(root, "dashboard-full.png");
        var divider = (Border)Find(window, "ShellToolbarDivider");
        var navigation = (StackPanel)Find(window, "ShellNavigation");
        var homeNavigationBounds = navigation.TransformToAncestor(root).TransformBounds(new Rect(navigation.RenderSize));
        Assert.Equal(Visibility.Visible, divider.Visibility);
        window.ShowLibrary();
        root.Measure(new Size(1280, 800));
        root.Arrange(new Rect(0, 0, 1280, 800));
        root.UpdateLayout();
        Assert.Equal(Visibility.Visible, divider.Visibility);
        Assert.Equal(homeNavigationBounds, navigation.TransformToAncestor(root).TransformBounds(new Rect(navigation.RenderSize)));
        var libraryButton = (Button)Find(window, "LibraryButton");
        Assert.True(Selector.GetIsSelected(libraryButton));
        var add = (Button)Find(window, "GlobalAddWorkButton");
        Assert.True(add.IsEnabled && add.Focusable);
        AssertWithin(add, root);
        AssertWithin((TextBox)Find(window, "GlobalSearchBox"), root);

        // A shown host includes the title bar, matching the real minimum window's viewport.
        window.ShowHome();
        var compactHost = new Window
        {
            Content = root, Width = 980, Height = 640, WindowStyle = window.WindowStyle,
            Style = window.Style, FontFamily = window.FontFamily, FontSize = window.FontSize,
            Foreground = window.Foreground, Background = window.Background,
            UseLayoutRounding = window.UseLayoutRounding, ShowActivated = false, ShowInTaskbar = false
        };
        TextOptions.SetTextFormattingMode(compactHost, TextOptions.GetTextFormattingMode(window));
        InputMethod.SetIsInputMethodEnabled(compactHost, false);
        try
        {
            compactHost.Show();
            compactHost.UpdateLayout();
            var covers = Descendants(window.HomeView).OfType<Image>()
                .Where(image => image.Name is "RecentCoverImage" or "RankCoverImage").ToArray();
            Assert.Equal(12, covers.Length);
            Assert.All(covers, image => Assert.Null(image.Source));
            var layout = Descendants(window.HomeView).OfType<FrameworkElement>()
                .Where(element => element.Name is "RecentCoverSize" or "RecentTitle" or "RecentCompletionDate"
                    or "RecentTimelineDot" or "RankThumbnail" or "RankTitle" or "RankScore" or "DashboardColumns")
                .ToArray();
            Rect Bounds(FrameworkElement element) =>
                element.TransformToAncestor(root).TransformBounds(new Rect(element.RenderSize));
            var firstLayout = layout.Select(Bounds).ToArray();
            WaitForCoverRequests(covers);
            compactHost.UpdateLayout();
            Assert.All(covers, image => Assert.NotNull(image.Source));
            Assert.Equal(firstLayout, layout.Select(Bounds));
            Assert.InRange(scroll.ScrollableHeight, 0, 1);
            foreach (var name in new[] { "DashboardRecentSection", "DashboardCollectionHeader" })
                AssertWithin((FrameworkElement)Find(window, name), scroll);
            AssertWithin(add, root);
            AssertWithin((TextBox)Find(window, "GlobalSearchBox"), root);
            SaveSnapshot(compactHost, "dashboard-full-compact.png");
            AssertDashboardRankingVisuals(window.HomeView, checkTextBounds: true, coversLoaded: true);

            var recentButton = Descendants(window.HomeView).OfType<Button>().First(button => button.Name == "RecentAction");
            var recentCover = Assert.Single(Descendants(recentButton).OfType<Image>(), image => image.Name == "RecentCoverImage");
            recentCover.SetCurrentValue(ShelfCoverLoading.PathProperty, coverPath + ".missing");
            Assert.True(ShelfCoverLoading.GetIsPending(recentCover));
            WaitForCoverRequests([recentCover]);
            Assert.Null(recentCover.Source);
            var missing = Assert.Single(Descendants(recentButton).OfType<Border>(), border => border.Name == "RecentPlaceholder");
            Assert.Equal(Visibility.Visible, missing.Visibility);
            AssertAuthorShelfKeyboard(window.HomeView, compactHost, add);
        }
        finally { compactHost.Close(); }
    }

    private static void WaitForCoverRequests(Image[] covers)
    {
        var elapsed = Stopwatch.StartNew();
        var frame = new DispatcherFrame();
        var timer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(15) };
        timer.Tick += (_, _) =>
        {
            if (covers.Any(ShelfCoverLoading.GetIsPending) && elapsed.Elapsed < TimeSpan.FromSeconds(5)) return;
            timer.Stop();
            frame.Continue = false;
        };
        timer.Start();
        Dispatcher.PushFrame(frame);
        Assert.All(covers, image => Assert.False(ShelfCoverLoading.GetIsPending(image), "Cover request did not settle."));
    }

    private static void AssertDashboardRankingVisuals(Yiye.Views.DashboardView view, bool checkTextBounds, bool coversLoaded = false)
    {
        static T Named<T>(DependencyObject root, string name) where T : FrameworkElement =>
            Assert.Single(Descendants(root).OfType<T>(), element => element.Name == name);

        static Rect Bounds(FrameworkElement element, FrameworkElement container) =>
            element.TransformToAncestor(container).TransformBounds(new Rect(element.RenderSize));

        foreach (var (section, expectedIds) in new[]
        {
            ("DashboardBookRanking", new[] { "3", "2", "1" }),
            ("DashboardScreenRanking", new[] { "6", "5", "4" })
        })
        {
            var ranking = (FrameworkElement)view.FindName(section);
            var buttons = Descendants(ranking).OfType<Button>().Where(button => button.Tag is ShowcaseCard).ToArray();
            Assert.Equal(expectedIds, buttons.Select(button => ((ShowcaseCard)button.Tag).WorkId));
            var firstCover = Bounds(Named<Grid>(buttons[0], "RankThumbnail"), ranking);
            var firstTitle = Bounds(Named<TextBlock>(buttons[0], "RankTitle"), ranking);
            var firstScore = Bounds(Named<TextBlock>(buttons[0], "RankScore"), ranking);
            for (var index = 0; index < buttons.Length; index++)
            {
                var button = buttons[index];
                Assert.Equal((index + 1).ToString("00"), Named<TextBlock>(button, "RankPosition").Text);
                var image = Named<Image>(button, "RankCoverImage");
                Assert.Equal(coversLoaded, image.Source is not null);
                Assert.Equal(!coversLoaded, ShelfCoverLoading.GetIsPending(image));
                AssertWithin(Named<Grid>(button, "RankThumbnail"), button);
                if (coversLoaded) AssertWithin(image, button);
                Assert.Equal(Visibility.Collapsed, Named<Border>(button, "RankPlaceholder").Visibility);
                Assert.Equal(coversLoaded ? Visibility.Collapsed : Visibility.Visible, Named<Border>(button, "RankPendingCover").Visibility);
                var score = Named<TextBlock>(button, "RankScore");
                Assert.Equal("3.5", score.Text);
                if (checkTextBounds)
                {
                    var title = Named<TextBlock>(button, "RankTitle");
                    var cover = Bounds(Named<Grid>(button, "RankThumbnail"), ranking);
                    Assert.Equal(firstCover.Size, cover.Size);
                    Assert.InRange(Math.Abs(cover.Left - firstCover.Left), 0, 1);
                    Assert.InRange(Math.Abs(Bounds(title, ranking).Left - firstTitle.Left), 0, 1);
                    Assert.InRange(Math.Abs(Bounds(score, ranking).Right - firstScore.Right), 0, 1);
                    AssertWithin(title, button);
                    AssertWithin(score, button);
                    AssertNoOverlap([title, score], button);
                }
            }
        }

        AssertAuthorShelfVisuals(view);
    }

    private static Border[] AssertAuthorShelfVisuals(Yiye.Views.DashboardView view)
    {
        var cloud = (ItemsControl)view.FindName("AuthorShelf");
        Assert.Equal(view.DashboardTopAuthors.Count, cloud.Items.Count);
        Assert.InRange(cloud.Items.Count, 0, 8);
        if (cloud.Items.Count == 0)
        {
            var authorSection = (FrameworkElement)view.FindName("DashboardAuthorRanking");
            Assert.Equal(Visibility.Collapsed, authorSection.Visibility);
            return [];
        }

        var layout = Assert.Single(Descendants(cloud).OfType<AuthorShelfPanel>());
        var containers = layout.Children.OfType<FrameworkElement>().ToArray();
        var visible = containers.Where(container => container.Visibility == Visibility.Visible).ToArray();
        Assert.InRange(visible.Length, 1, cloud.Items.Count);
        Assert.Equal(view.DashboardTopAuthors.Take(visible.Length), visible.Select(container => (AuthorCard)container.DataContext));
        Assert.All(containers.Skip(visible.Length), container => Assert.Equal(Visibility.Hidden, container.Visibility));
        AssertNoOverlap(visible, layout);
        var words = visible.Select(container => Assert.Single(Descendants(container).OfType<Border>(), border => border.Name == "AuthorSpine")).ToArray();
        foreach (var word in words)
        {
            var card = Assert.IsType<AuthorCard>(word.DataContext);
            var label = Assert.Single(Descendants(word).OfType<TextBlock>(), text => text.Name == "AuthorSpineLabel");
            Assert.Equal(card.SpineLabel, label.Text);
            Assert.True(word.Focusable);
            AssertWithin(word, cloud);
            AssertWithin(label, word);
            var summary = $"{card.Author}\n{card.Score:0.0} / 5.0（已评 {card.Value.WorkCount} 本）";
            Assert.Equal(summary, System.Windows.Automation.AutomationProperties.GetName(word));
        }
        AssertNoOverlap(words, cloud);
        return words;
    }

    private static void AssertAuthorShelfLayouts(Yiye.Views.DashboardView view, DashboardShowcaseItem[] samples)
    {
        var panel = (FrameworkElement)view.FindName("DashboardShowcasePanel");
        var cloud = (ItemsControl)view.FindName("AuthorShelf");
        var candidates = Enumerable.Range(1, 10).Select(index => new DashboardAuthorRank
        {
            Position = index,
            Author = new[] { "孙立天", "加西亚·马尔克斯", "林晓光", "余华", "Jane Austen", "村上春树", "齐格蒙特·鲍曼", "毛姆", "鲁迅", "沈从文" }[index - 1],
            WorkCount = 1, RatingCount = 1, Score = 4.2
        }).ToArray();
        void RenderAuthors(IEnumerable<DashboardAuthorRank> authors)
        {
            view.Render([new MediaWork { Id = "sample", Title = "作品", Kind = "book" }],
                new DashboardShowcase { CompletedWorks = samples, TopAuthors = authors.ToArray() });
        }
        void Layout()
        {
            for (var pass = 0; pass < 2; pass++)
            {
                panel.Measure(new Size(1500, double.PositiveInfinity));
                panel.Arrange(new Rect(0, 0, 1500, panel.DesiredSize.Height));
                panel.UpdateLayout();
            }
        }
        cloud.Width = 420;
        foreach (var count in new[] { 8, 0, 1, 3, 8 })
        {
            RenderAuthors(candidates.Take(count));
            Layout();
            Assert.Equal(count, AssertAuthorShelfVisuals(view).Length);
        }
        RenderAuthors(candidates);
        cloud.Width = 120;
        Layout();
        var narrow = AssertAuthorShelfVisuals(view);
        Assert.InRange(narrow.Length, 1, 7);
        var positions = narrow.Select(word => word.TransformToAncestor(cloud).TransformBounds(new Rect(word.RenderSize))).ToArray();
        for (var repeat = 0; repeat < 3; repeat++)
        {
            panel.InvalidateMeasure();
            Layout();
            var words = AssertAuthorShelfVisuals(view);
            Assert.Equal(positions, words.Select(word => word.TransformToAncestor(cloud).TransformBounds(new Rect(word.RenderSize))));
        }
        cloud.Width = 420;
        Layout();
        var mixed = AssertAuthorShelfVisuals(view);
        Assert.Equal(8, mixed.Length);
        Assert.Contains(mixed, word => ((AuthorCard)word.DataContext).IsShortCjk);
        Assert.Contains(mixed, word => ((AuthorCard)word.DataContext).IsRotatedLabel);
        Assert.Equal("马\n尔\n克\n斯", view.DashboardTopAuthors.Single(card => card.Author == "加西亚·马尔克斯").SpineLabel);
        Assert.Equal("鲍\n曼", view.DashboardTopAuthors.Single(card => card.Author == "齐格蒙特·鲍曼").SpineLabel);
        SaveSnapshot(panel, "author-shelf-mixed-directions.png");

        RenderAuthors(new[] { "托马斯·曼", "海因里希·曼", "曼" }.Select((name, index) => new DashboardAuthorRank
        {
            Position = index + 1, Author = name, WorkCount = 1, RatingCount = 1, Score = 4.2
        }));
        Layout();
        Assert.Equal(3, AssertAuthorShelfVisuals(view).Length);
        Assert.All(view.DashboardTopAuthors, author => Assert.Equal(author.Author, author.SpineName));

        RenderAuthors([new DashboardAuthorRank
        { Position = 1, Author = "一位名字很长的作者，完整姓名和评分可在提示中阅读", WorkCount = 2, RatingCount = 2, Score = 4.2 }]);
        cloud.Width = 160;
        Layout();
        var longName = Assert.Single(AssertAuthorShelfVisuals(view));
        Assert.Equal(TextTrimming.CharacterEllipsis,
            Assert.Single(Descendants(longName).OfType<TextBlock>(), text => text.Name == "AuthorSpineLabel").TextTrimming);
        SaveSnapshot(panel, "author-shelf-long-name.png");
        cloud.Width = double.NaN;
    }

    private static void AssertAuthorShelfKeyboard(Yiye.Views.DashboardView view, Window host, Button nextControl)
    {
        var score = (TextBlock)view.FindName("AuthorSpotlightScore");
        void AssertAuthorScore(Border focusedWord)
        {
            SettleAnimations();
            var card = Assert.IsType<AuthorCard>(focusedWord.DataContext);
            Assert.Equal(Visibility.Visible, score.Visibility);
            Assert.Equal(card.SpotlightSummary, score.Text);
            var heading = (Grid)view.FindName("AuthorHeadingPanel");
            AssertWithin(score, heading);
        }

        var cloud = (ItemsControl)view.FindName("AuthorShelf");
        var oldWidth = host.Width;
        var oldHeight = host.Height;
        var wasHitTestVisible = cloud.IsHitTestVisible;
        try
        {
            // Keep the desktop pointer from taking over the score while testing keyboard focus.
            cloud.IsHitTestVisible = false;
            var word = AssertAuthorShelfVisuals(view)[0];
            host.Activate();
            Assert.True(nextControl.Focus());
            SettleAnimations();
            var surface = Assert.IsType<Border>(word.Child);
            var restingHitBounds = word.TransformToAncestor(cloud).TransformBounds(new Rect(word.RenderSize));
            var restingTop = surface.TranslatePoint(new Point(), word).Y;
            Assert.True(word.Focus());
            Assert.True(word.IsKeyboardFocused);
            AssertAuthorScore(word);
            Assert.Equal(restingHitBounds, word.TransformToAncestor(cloud).TransformBounds(new Rect(word.RenderSize)));
            Assert.True(surface.TranslatePoint(new Point(), word).Y < restingTop);
            var escape = new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(word), Environment.TickCount, Key.Escape)
            { RoutedEvent = Keyboard.PreviewKeyDownEvent };
            word.RaiseEvent(escape);
            Assert.True(escape.Handled);
            Assert.Equal(Visibility.Collapsed, score.Visibility);
            Assert.True(nextControl.Focus());
            Assert.True(word.Focus());
            AssertAuthorScore(word);
            Assert.True(nextControl.Focus());
            Assert.Equal(Visibility.Collapsed, score.Visibility);

            host.Width = 1600;
            host.Height = 800;
            cloud.Width = 420;
            host.UpdateLayout();
            SettleAnimations();
            var words = AssertAuthorShelfVisuals(view);
            Assert.Equal(8, words.Length);
            var longName = Assert.Single(words, item => ((AuthorCard)item.DataContext).Author == "加西亚·马尔克斯");
            Assert.True(longName.Focus());
            AssertAuthorScore(longName);
            var lastWord = words[^1];
            Assert.True(lastWord.Focus());
            AssertAuthorScore(lastWord);
            cloud.Width = 60;
            host.UpdateLayout();
            SettleAnimations();
            Assert.False(lastWord.IsVisible);
            Assert.Equal(Visibility.Collapsed, score.Visibility);
        }
        finally
        {
            cloud.IsHitTestVisible = wasHitTestVisible;
            cloud.Width = double.NaN;
            host.Width = oldWidth;
            host.Height = oldHeight;
            host.UpdateLayout();
            nextControl.Focus();
        }
    }

    private static void AssertDashboardRankingLayout(FrameworkElement panel, FrameworkElement[] groups, bool sideBySide)
    {
        Assert.All(groups, group => Assert.True(group.ActualWidth > 0 && group.ActualHeight > 0));
        AssertNoOverlap(groups, panel);
        var bounds = groups.Select(group => group.TransformToAncestor(panel).TransformBounds(new Rect(group.RenderSize))).ToArray();
        Assert.InRange(Math.Abs(bounds[0].Left), 0, 1);
        Assert.InRange(Math.Abs(panel.ActualWidth - bounds[^1].Right), 0, 1);
        for (var index = 1; index < bounds.Length; index++)
        {
            if (sideBySide)
            {
                Assert.InRange(Math.Abs(bounds[index].Top - bounds[0].Top), 0, 1);
                Assert.InRange(bounds[index].Left - bounds[index - 1].Right, 0, 12);
            }
            else
            {
                Assert.InRange(Math.Abs(bounds[index].Left - bounds[0].Left), 0, 1);
                Assert.True(bounds[index].Top >= bounds[index - 1].Bottom);
            }
        }
    }

    private static void AssertLibraryCoverLoading(TempDatabase context, string coverPath)
    {
        var coldPath = Path.Combine(context.Root, "cold-library-cover.png");
        File.Copy(coverPath, coldPath);
        var covered = new MediaWork { Title = "Available cover", Kind = "book", PrimaryCoverPath = coldPath };
        var broken = new MediaWork { Title = "Missing file", Kind = "book", PrimaryCoverPath = coldPath + ".missing" };
        var noCover = new MediaWork { Title = "No cover", Kind = "book" };
        var view = new Yiye.Views.LibraryView();
        view.SetWorks([covered, broken, noCover]);
        var host = new Window { Content = view, Width = 900, Height = 650, ShowActivated = false, ShowInTaskbar = false };
        try
        {
            host.Show();
            host.UpdateLayout();
            ListBoxItem Tile(MediaWork work) => Assert.Single(Descendants(view).OfType<ListBoxItem>(),
                item => item.DataContext is WorkCard card && card.Id == work.Id);
            Image Cover(MediaWork work) => Assert.Single(Descendants(Tile(work)).OfType<Image>(), image => image.Name == "ShelfCover");
            bool ShowsFallback(MediaWork work) => Assert.Single(Descendants(Tile(work)).OfType<TextBlock>(),
                label => label.Name == "ShelfCoverFallbackGlyph").IsVisible;
            Rect Bounds(MediaWork work) => Tile(work).TransformToAncestor(view).TransformBounds(new Rect(Tile(work).RenderSize));

            var firstCover = Cover(covered);
            Assert.True(ShelfCoverLoading.GetIsPending(firstCover));
            Assert.Null(firstCover.Source);
            Assert.False(ShowsFallback(covered));
            Assert.False(ShowsFallback(broken));
            Assert.True(ShowsFallback(noCover));
            var firstBounds = Bounds(covered);

            WaitForCoverRequests([firstCover, Cover(broken)]);
            host.UpdateLayout();
            Assert.NotNull(firstCover.Source);
            Assert.False(ShowsFallback(covered));
            Assert.True(ShowsFallback(broken));
            Assert.Equal(firstBounds, Bounds(covered));

            view.SetFilter("book", "Available");
            host.UpdateLayout();
            var cachedCover = Cover(covered);
            Assert.Same(firstCover.Source, cachedCover.Source);
            Assert.False(ShelfCoverLoading.GetIsPending(cachedCover));
        }
        finally { host.Close(); }
    }

    private static void AssertStartupCoverPreloadIsReleased(TempDatabase context, string coverPath)
    {
        var warmPath = Path.Combine(context.Root, "warm-library-cover.png");
        File.Copy(coverPath, warmPath);
        var view = new Yiye.Views.LibraryView { Visibility = Visibility.Collapsed };
        view.SetWorks([new MediaWork { Title = "Warm cover", Kind = "book", PrimaryCoverPath = warmPath }]);
        var host = new Window { Content = view, Width = 900, Height = 650, ShowActivated = false, ShowInTaskbar = false };
        try
        {
            host.Show();
            const System.Reflection.BindingFlags members = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
            var preload = (Task)view.GetType().GetMethod("PrepareStartupCoversAsync", members)!.Invoke(view, null)!;
            var frame = new DispatcherFrame();
            var timeout = new DispatcherTimer { Interval = TimeSpan.FromSeconds(5) };
            timeout.Tick += (_, _) => frame.Continue = false;
            _ = preload.ContinueWith(_ => view.Dispatcher.InvokeAsync(() => frame.Continue = false), TaskScheduler.Default);
            timeout.Start();
            Dispatcher.PushFrame(frame);
            timeout.Stop();
            Assert.True(preload.IsCompletedSuccessfully, "Startup cover preloading did not complete.");
            var retained = (List<BitmapSource>)view.GetType().GetField("_startupCovers", members)!.GetValue(view)!;
            var warmed = Assert.Single(retained);

            view.Visibility = Visibility.Visible;
            host.UpdateLayout();
            var cover = Assert.Single(Descendants(view).OfType<Image>(), image => image.Name == "ShelfCover");
            WaitForCoverRequests([cover]);
            view.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
            Assert.Same(warmed, cover.Source);
            Assert.Empty(retained);
        }
        finally { host.Close(); }
    }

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
            var item = Assert.Single(Descendants((FrameworkElement)Find(window, "WorkList")).OfType<ListBoxItem>(),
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
            Open(book);
            AddTag("建筑美学", fromSuggestion: true);
            AddTag("会重读");
            Open(film);
            AddTag("建筑美学");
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
            SaveSnapshot(window, "work-tags-with-grades.png");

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

    private static void AssertLibraryLayout(TempDatabase context, string coverPath)
    {
        var window = new MainWindow(new LibraryApplication(context.Database));
        window.ShowLibrary();
        var works = Enumerable.Range(0, 12).Select(index => new MediaWork
        {
            Title = index == 11 ? "走夜路请放声歌唱：一段较长的副题" : $"收藏作品 {index:00}",
            Kind = index < 9 ? "book" : "screen", PrimaryCoverPath = coverPath, AggregateRank = 2.4,
            ExperienceCount = 1, LatestActivityOn = new DateOnly(2026, 9, 18)
        }).ToList();
        window.LibraryView.SetWorks(works);
        var list = (ListBox)Find(window, "WorkList");
        var monthOverview = (ScrollViewer)Find(window, "MonthOverview");
        var nextPage = (Button)Find(window, "NextPageButton");
        var previousPage = (Button)Find(window, "PreviousPageButton");
        var root = (Grid)window.Content;
        window.Content = null;
        root.DataContext = window;
        root.Resources = window.Resources;
        double width = 1280, height = 800;
        void Layout()
        {
            for (var pass = 0; pass < 2; pass++)
            {
                root.Measure(new Size(width, height));
                root.Arrange(new Rect(0, 0, width, height));
                root.UpdateLayout();
            }
        }
        void AssertCurrentPage()
        {
            Assert.Equal(window.LibraryView.PageWorks.Select(work => work.Id).Order(),
                list.Items.OfType<WorkCard>().Select(work => work.Id).Order());
            var tiles = Descendants(list).OfType<ListBoxItem>().ToArray();
            Assert.Equal(window.LibraryView.PageWorks.Count, tiles.Length);
            var groups = list.Items.Groups!.Cast<CollectionViewGroup>().Where(group => group.ItemCount > 0).ToArray();
            Assert.Equal(window.LibraryView.PageWorks.Select(work => work.KindLabel).Distinct(), groups.Select(group => group.Name));
            var panels = Descendants(list).OfType<Border>()
                .Where(panel => panel.Name == "ShelfGroupPanel" && panel.ActualHeight > 0).ToArray();
            Assert.Equal(groups.Length, panels.Length);
            AssertNoOverlap(panels, list);
            Assert.All(panels, panel => AssertWithin(panel, list));
            AssertNoOverlap(tiles, list);
            foreach (var tile in tiles)
            {
                AssertWithin(tile, list);
                Assert.True(tile.Focusable);
                var image = Assert.Single(Descendants(tile).OfType<Image>());
                Assert.Equal(coverPath, Yiye.Behaviors.ShelfCoverLoading.GetPath(image));
            }
            var scroll = Descendants(list).OfType<ScrollViewer>().Single();
            AssertScrollAccess(scroll);
            Assert.InRange(scroll.ScrollableHeight, 0, 1);
            AssertWithin((FrameworkElement)Find(window, "LibraryPager"), root);
            AssertWithin(nextPage, root);
            AssertWithin(previousPage, root);
        }
        void AssertEveryWorkIsReachable()
        {
            window.LibraryView.SetPage(0);
            Layout();
            Assert.False(previousPage.IsEnabled);
            var found = new HashSet<string>();
            var pages = window.LibraryView.PageCount;
            for (var page = 0; page < pages; page++)
            {
                Assert.Equal(page, window.LibraryView.PageIndex);
                AssertCurrentPage();
                foreach (var card in window.LibraryView.PageWorks)
                    Assert.True(found.Add(card.Id), "A work should appear once across library pages.");
                Assert.Equal(page + 1 < pages, nextPage.IsEnabled);
                if (page + 1 < pages)
                {
                    Assert.True(nextPage.Focusable);
                    nextPage.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    Layout();
                }
            }
            Assert.Equal(works.Select(work => work.Id).Order(), found.Order());
            if (pages > 1)
            {
                Assert.True(previousPage.IsEnabled && previousPage.Focusable);
                previousPage.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Layout();
                Assert.Equal(pages - 2, window.LibraryView.PageIndex);
            }
            window.LibraryView.SetPage(0);
            Layout();
        }
        try
        {
            Layout();
            Assert.False(window.LibraryView.IsMonthView);
            Assert.Equal(Visibility.Visible, list.Visibility);
            Assert.Equal(Visibility.Collapsed, monthOverview.Visibility);
            Assert.Equal(1, window.LibraryView.PageCount);
            Assert.Equal(works.Count, list.Items.Count);
            AssertEveryWorkIsReachable();
            SaveSnapshot(root, "library-grid.png");

            width = 980; height = 640;
            Layout();
            void AssertSelectionIndicator(string name, Visibility visibility)
            {
                var button = Assert.IsType<Button>(window.LibraryView.FindName(name));
                var indicator = Assert.IsType<Border>(button.Template.FindName("SelectionIndicator", button));
                Assert.Equal(visibility, indicator.Visibility);
                if (visibility == Visibility.Visible) AssertWithin(indicator, button);
            }
            void Choose(string name)
            {
                Assert.IsType<Button>(window.LibraryView.FindName(name)).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Layout();
            }

            AssertSelectionIndicator("AllFilterButton", Visibility.Visible);
            Choose("ScreenFilterButton");
            AssertSelectionIndicator("AllFilterButton", Visibility.Collapsed);
            AssertSelectionIndicator("ScreenFilterButton", Visibility.Visible);
            Choose("MonthViewButton");
            AssertSelectionIndicator("CoverViewButton", Visibility.Collapsed);
            AssertSelectionIndicator("MonthViewButton", Visibility.Visible);
            AssertSelectionIndicator("ScreenFilterButton", Visibility.Visible);
            Choose("CoverViewButton");
            Choose("AllFilterButton");
            AssertSelectionIndicator("MonthViewButton", Visibility.Collapsed);
            AssertSelectionIndicator("CoverViewButton", Visibility.Visible);
            Assert.True(window.LibraryView.PageCount > 1, "A compact window should use fewer works per page.");
            AssertEveryWorkIsReachable();
            SaveSnapshot(root, "library-grid-compact.png");
            width = 1280; height = 800;
            Layout();

            window.LibraryView.SetMonthView(true);
            Layout();
            Assert.Single(window.LibraryView.LibraryMonths);
            Assert.Single(window.LibraryView.PageMonths);
            Assert.Equal(Visibility.Collapsed, list.Visibility);
            Assert.Equal(Visibility.Visible, monthOverview.Visibility);
            Assert.InRange(monthOverview.ScrollableHeight, 0, 1);
            SaveSnapshot(root, "library-months.png");
            var monthButton = Descendants(monthOverview).OfType<Button>().Single(button => button.Name == "MonthDeckButton");
            AssertWithin(monthButton, monthOverview);
            monthButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Layout();
            Assert.Equal(Visibility.Collapsed, monthOverview.Visibility);
            Assert.Equal(Visibility.Visible, list.Visibility);
            Assert.Equal(works.Count, window.LibraryView.ExpandedMonthWorks.Count);
            AssertEveryWorkIsReachable();

            for (var index = 12; index < 20; index++)
                works.Add(new MediaWork
                {
                    Title = $"收藏作品 {index:00}", Kind = "book", PrimaryCoverPath = coverPath,
                    LatestActivityOn = new DateOnly(2026, 9, 18)
                });
            window.LibraryView.SetWorks(works);
            window.LibraryView.OpenMonth("2026-09");
            Layout();
            Assert.True(window.LibraryView.PageCount > 1);
            Assert.Equal(works.Count, window.LibraryView.ExpandedMonthWorks.Count);
            AssertEveryWorkIsReachable();
            ((Button)Find(window, "MonthBackButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Layout();
            Assert.Equal(Visibility.Visible, monthOverview.Visibility);
            Assert.Equal(Visibility.Collapsed, list.Visibility);
            Assert.Empty(window.LibraryView.ExpandedMonthWorks);
            Assert.Equal(works.Count, Assert.Single(window.LibraryView.LibraryMonths).Works.Count);
            window.LibraryView.SetMonthView(false);
            Layout();
            Assert.Equal(Visibility.Visible, list.Visibility);
            Assert.Equal(0, window.LibraryView.PageIndex);
            AssertEveryWorkIsReachable();

            var datedWorks = Enumerable.Range(0, 18).Select(index => new MediaWork
            {
                Title = $"月份作品 {index}", Kind = "book", PrimaryCoverPath = coverPath,
                LatestActivityOn = new DateOnly(2025, 1, 1).AddMonths(index)
            }).ToArray();
            window.LibraryView.SetWorks(datedWorks);
            window.LibraryView.SetMonthView(true);
            Layout();
            Assert.True(window.LibraryView.PageCount > 1);
            var visitedMonths = new HashSet<string>();
            for (var page = 0; page < window.LibraryView.PageCount; page++)
            {
                Assert.Equal(page, window.LibraryView.PageIndex);
                var decks = Descendants(monthOverview).OfType<Button>().Where(button => button.Name == "MonthDeckButton").ToArray();
                Assert.Equal(window.LibraryView.PageMonths.Count, decks.Length);
                AssertNoOverlap(decks, monthOverview);
                Assert.All(decks, deck => AssertWithin(deck, monthOverview));
                Assert.InRange(monthOverview.ScrollableHeight, 0, 1);
                foreach (var month in window.LibraryView.PageMonths) Assert.True(visitedMonths.Add(month.Key));
                if (page + 1 < window.LibraryView.PageCount)
                {
                    nextPage.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    Layout();
                }
            }
            Assert.Equal(window.LibraryView.LibraryMonths.Select(month => month.Key).Order(), visitedMonths.Order());
            var overviewPage = window.LibraryView.PageIndex;
            var lastMonth = window.LibraryView.PageMonths[^1];
            window.LibraryView.OpenMonth(lastMonth.Key);
            Layout();
            Assert.Equal(lastMonth.Key, window.LibraryView.Selection.ExpandedMonthKey);
            ((Button)Find(window, "MonthBackButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Layout();
            Assert.Equal(overviewPage, window.LibraryView.PageIndex);
            Assert.Contains(window.LibraryView.PageMonths, month => month.Key == lastMonth.Key);
            window.ShowHome();
            Assert.Equal(Visibility.Collapsed, window.LibraryView.Visibility);
            Assert.Equal(Visibility.Visible, ((FrameworkElement)Find(window, "ShellNavigation")).Visibility);
            Assert.True(Selector.GetIsSelected((Button)Find(window, "HomeButton")));
        }
        finally { window.Close(); }
    }

    private static void AssertMonthFiltering()
    {
        var book = new MediaWork { Title = "September book", Author = "Writer", Kind = "book", LatestActivityOn = new DateOnly(2026, 9, 20) };
        var screen = new MediaWork { Title = "August screen", Kind = "screen", LatestActivityOn = new DateOnly(2026, 8, 20) };
        var undated = new MediaWork { Title = "Unrecorded", Kind = "book" };
        var view = new Yiye.Views.LibraryView();
        var list = (ListBox)view.FindName("WorkList");
        view.SetWorks([book, screen, undated]);
        view.Measure(new Size(1160, 680));
        view.Arrange(new Rect(0, 0, 1160, 680));
        view.UpdateLayout();
        Assert.Equal(3, view.LibraryMonths.Count);
        Assert.False(view.IsMonthView);
        Assert.Equal(3, list.Items.Count);
        Assert.Equal(Visibility.Visible, list.Visibility);
        view.OpenMonth(view.LibraryMonths[0].Key);
        Assert.True(view.IsMonthView);
        Assert.Equal(book.Id, Assert.Single(view.ExpandedMonthWorks).Id);
        view.SetFilter("all", "Writer");
        Assert.Equal(book.Id, Assert.Single(Assert.Single(view.LibraryMonths).Works).Id);
        Assert.Empty(view.ExpandedMonthWorks);
        Assert.Equal(Visibility.Visible, ((ScrollViewer)view.FindName("MonthOverview")).Visibility);
        view.SetFilter("screen", "");
        Assert.Equal(screen.Id, Assert.Single(Assert.Single(view.LibraryMonths).Works).Id);
        view.SetMonthView(false);
        Assert.Equal(screen.Id, Assert.IsType<WorkCard>(Assert.Single(list.Items.Cast<object>())).Id);
        Assert.Equal("影视", Assert.Single(list.Items.Groups!.Cast<CollectionViewGroup>(), group => group.ItemCount > 0).Name);
        string? requested = null;
        view.WorkRequested += id => requested = id;
        list.SelectedItem = view.VisibleWorks[0];
        Assert.Equal(screen.Id, requested);
        Assert.Null(list.SelectedItem);
        view.SetFilter("screen", "missing");
        Assert.Empty(view.LibraryMonths);
        Assert.Empty(view.ExpandedMonthWorks);
        Assert.Equal(Visibility.Visible, ((FrameworkElement)view.FindName("EmptyState")).Visibility);
        Assert.Equal(Visibility.Collapsed, ((FrameworkElement)view.FindName("MonthOverview")).Visibility);
        Assert.Equal(Visibility.Collapsed, list.Visibility);
    }

    private static void AssertDetailLayout(TempDatabase context, string coverPath)
    {
        var window = new MainWindow(new LibraryApplication(context.Database));
        window.DetailView.Visibility = Visibility.Visible;
        window.HomeView.Visibility = Visibility.Collapsed;
        ((ScrollViewer)Find(window, "DashboardScroll")).Visibility = Visibility.Collapsed;
        var work = new MediaWork
        {
            Id = "detail-layout", Title = "真事隐", Subtitle = "康熙废储与正史虚构", Author = "孙立天", Kind = "book",
            ExperienceCount = 1, RatedExperienceCount = 1, AggregateRank = 3.5, LatestActivityOn = new DateOnly(2026, 9, 13)
        };
        var covers = new[] { new WorkCover { WorkId = work.Id, FileName = Path.GetFileName(coverPath), FilePath = coverPath } };
        var experiences = Enumerable.Range(1, 200).Select(index => new MediaExperience
        {
            WorkId = work.Id, CompletedOn = new DateOnly(2026, 9, 1).AddDays(index),
            Allure = 3, Immersion = 4, Rationality = 5, Illumination = 4,
            Notes = $"第 {index} 次阅读的记录。这里保留当时记下的内容，之后仍可以打开查看和编辑。"
        }).ToArray();
        window.DetailView.Render(new WorkDetail(work, covers, experiences.Take(1).ToArray()));
        var scroll = (ScrollViewer)Find(window, "DetailScroll");
        var root = (Grid)window.Content;
        window.Content = null;
        root.DataContext = window;
        root.Resources = window.Resources;
        void Layout(double height)
        {
            root.Measure(new Size(1280, height));
            root.Arrange(new Rect(0, 0, 1280, height));
            root.UpdateLayout();
        }
        foreach (var height in new[] { 800d, 640d, 800d })
        {
            Layout(height);
            AssertDetailActions(window);
            AssertScrollAccess(scroll);
        }
        var allHistory = (System.Windows.Controls.Primitives.ToggleButton)Find(window, "AllHistoryToggle");
        Assert.Equal(Visibility.Collapsed, allHistory.Visibility);
        SaveSnapshot(root, "detail-single-record.png");
        var pending = new[]
        {
            new MediaExperience { WorkId = work.Id, StartedOn = new DateOnly(2026, 9, 9), UpdatedAt = new DateTimeOffset(2026, 9, 9, 0, 0, 0, TimeSpan.Zero) },
            new MediaExperience { WorkId = work.Id, Notes = "待完成笔记", UpdatedAt = new DateTimeOffset(2026, 9, 10, 0, 0, 0, TimeSpan.Zero) }
        };
        window.DetailView.Render(new WorkDetail(work, covers, [.. experiences, .. pending]));
        var host = new Window { Content = root, Width = 1280, Height = 800, WindowStyle = WindowStyle.None, ShowActivated = false };
        InputMethod.SetIsInputMethodEnabled(host, false);
        try
        {
            host.Show();
            host.UpdateLayout();
            var history = (ListBox)Find(window, "HistoryList");
            Assert.Equal(experiences.Length, window.DetailView.CompletedExperiences.Count);
            var pendingLatest = (ContentControl)Find(window, "LatestPendingRecord");
            Assert.Equal(pending[1].Id, Assert.IsType<ExperienceCard>(pendingLatest.Content).Id);
            var pendingDisclosure = (Expander)Find(window, "PendingRecordsDisclosure");
            Assert.False(pendingDisclosure.IsExpanded);
            Assert.Equal("全部待完成记录（2）", pendingDisclosure.Header);
            pendingDisclosure.IsExpanded = true;
            host.UpdateLayout();
            var pendingButton = Assert.Single(Descendants(history).OfType<Button>(),
                button => button.Tag is ExperienceCard card && card.Id == pending[0].Id);
            Assert.True(pendingButton.IsVisible);
            Assert.Equal(pending[0].Id, Assert.IsType<ExperienceCard>(pendingButton.Tag).Id);
            pendingDisclosure.IsExpanded = false;
            host.UpdateLayout();
            var latest = (ContentControl)Find(window, "LatestCompletedRecord");
            Assert.Equal(experiences[^1].Id, Assert.IsType<ExperienceArchiveCard>(latest.Content).Experience.Id);
            Assert.Empty(Descendants(latest).OfType<Expander>());
            Assert.Contains(Descendants(latest).OfType<TextBlock>(), note => note.Name == "ArchiveNotes" && note.IsVisible);
            Assert.Equal(2, history.Items.Count);
            Assert.Equal("全部记录（200）", allHistory.Content);
            allHistory.IsChecked = true;
            host.UpdateLayout();
            Assert.Equal(experiences.Length + 1, history.Items.Count);
            Assert.True(scroll.ScrollableHeight > 0, "Long records should expand into the page's scroll area.");
            scroll.ScrollToTop();
            host.UpdateLayout();
            Assert.Equal(0, scroll.VerticalOffset);
            history.ScrollIntoView(history.Items[2]);
            DrainDispatcher(host.Dispatcher);
            host.UpdateLayout();
            Assert.InRange(Descendants(history).OfType<Expander>().Count(expander => expander.Name == "ArchiveDisclosure"), 1, 30);
            var historyOffset = scroll.VerticalOffset;
            var first = Assert.IsType<ListBoxItem>(history.ItemContainerGenerator.ContainerFromIndex(2));
            first.RaiseEvent(new MouseWheelEventArgs(Mouse.PrimaryDevice, Environment.TickCount, -120)
            { RoutedEvent = Mouse.MouseWheelEvent });
            DrainDispatcher(host.Dispatcher);
            host.UpdateLayout();
            Assert.True(scroll.VerticalOffset > historyOffset, "The wheel over a record must scroll the detail page.");
            scroll.ScrollToBottom();
            DrainDispatcher(host.Dispatcher);
            host.UpdateLayout();
            var last = Assert.IsAssignableFrom<FrameworkElement>(history.ItemContainerGenerator.ContainerFromItem(window.DetailView.CompletedExperiences[^1]));
            AssertWithin(last, history, vertical: false);
            var lastDisclosure = Assert.Single(Descendants(last).OfType<Expander>());
            Assert.False(lastDisclosure.IsExpanded);
            lastDisclosure.IsExpanded = true;
            host.UpdateLayout();
            var edit = Assert.Single(Descendants(last).OfType<Button>());
            edit.BringIntoView();
            var frame = new DispatcherFrame();
            host.Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, new Action(() => frame.Continue = false));
            Dispatcher.PushFrame(frame);
            host.UpdateLayout();
            Assert.True(edit.IsEnabled && edit.Focusable);
            AssertWithin(edit, scroll);
            AssertScrollAccess(scroll);
            scroll.ScrollToTop();
            host.UpdateLayout();
            Assert.Contains(Descendants(latest).OfType<TextBlock>(), note => note.Name == "ArchiveNotes" && note.IsVisible);
            allHistory.IsChecked = false;
            Assert.False(window.DetailView.CompletedExperiences[^1].IsExpanded);
            Assert.Equal(2, history.Items.Count);
        }
        finally { host.Close(); window.Close(); }
    }

    private static void SnapshotWindow(Window window, string fileName)
    {
        window.Show();
        window.UpdateLayout();
        SaveSnapshot(window, fileName);
        window.Hide();
    }

    private static void AssertDetailActions(MainWindow window)
    {
        var scroll = (ScrollViewer)Find(window, "DetailScroll");
        scroll.ScrollToTop();
        scroll.UpdateLayout();
        var cover = (Viewbox)Find(window, "CoverViewport");
        var information = (FrameworkElement)Find(window, "CoverPlate");
        var records = (FrameworkElement)Find(window, "DetailRecordsPanel");
        Assert.NotNull(window.DetailView.CoverImageSource);
        AssertWithin(information, scroll, vertical: false);
        AssertWithin(records, scroll, vertical: false);
        AssertNoOverlap([information, records], scroll);
        AssertWithin((TextBlock)Find(window, "DetailTitleText"), information);
        AssertWithin((FrameworkElement)Find(window, "HistoryTitle"), records);
        AssertWithin(cover, scroll, vertical: false);
        var menu = (Button)Find(window, "WorkMenuButton");
        Assert.True(menu.IsEnabled && menu.Focusable);
        AssertWithin(menu, information);
        var summary = (FrameworkElement)Find(window, "SummarySurface");
        var work = Assert.IsType<MediaWork>(window.DetailView.Work);
        Assert.Equal(work.AggregateRank.HasValue ? Visibility.Visible : Visibility.Collapsed, summary.Visibility);
        if (work.AggregateRank is { } rank)
        {
            var ring = (ScoreRing)Find(window, "DetailScoreRing");
            Assert.Equal(RatingScale.GetPercentage(rank), ring.Progress);
            Assert.Equal(rank.ToString("0.0"), ((TextBlock)Find(window, "DetailRankValueText")).Text);
            AssertWithin(summary, information);
            AssertNoOverlap([summary, menu, (FrameworkElement)Find(window, "HeroInformation")], information);
        }
        var actions = (FrameworkElement)Find(window, "HeroActions");
        var buttons = Descendants(actions).OfType<Button>().ToArray();
        Assert.NotEmpty(buttons);
        AssertNoOverlap(buttons, actions);
        foreach (var button in buttons)
        {
            Assert.True(button.IsEnabled && button.Focusable);
            AssertWithin(button, actions);
            button.BringIntoView();
            scroll.UpdateLayout();
            AssertWithin(button, scroll);
        }
        scroll.ScrollToTop();
        scroll.UpdateLayout();
    }

    private static void AssertScrollAccess(ScrollViewer scroll)
    {
        Assert.True(scroll.ViewportWidth > 0 && scroll.ViewportHeight > 0, "The content viewport must be visible.");
        Assert.True(scroll.ExtentWidth <= scroll.ViewportWidth + 1,
            $"Content must fit horizontally: extent={scroll.ExtentWidth}, viewport={scroll.ViewportWidth}.");
        scroll.ScrollToBottom();
        scroll.UpdateLayout();
        Assert.InRange(Math.Abs(scroll.VerticalOffset - scroll.ScrollableHeight), 0, 1);
        scroll.ScrollToTop();
        scroll.UpdateLayout();
        Assert.InRange(scroll.VerticalOffset, 0, 1);
    }

    private static void AssertWithin(FrameworkElement element, FrameworkElement container, bool vertical = true)
    {
        Assert.True(element.ActualWidth > 0 && element.ActualHeight > 0, $"{element.Name} must be rendered.");
        var bounds = element.TransformToAncestor(container).TransformBounds(new Rect(element.RenderSize));
        Assert.True(bounds.Left >= -0.5 && bounds.Right <= container.ActualWidth + 0.5,
            $"{element.Name} exceeds horizontal bounds: {bounds}, container width={container.ActualWidth}.");
        if (vertical)
            Assert.True(bounds.Top >= -0.5 && bounds.Bottom <= container.ActualHeight + 0.5,
                $"{element.Name} must be reachable within the viewport: {bounds}, container height={container.ActualHeight}.");
    }

    private static void AssertNoOverlap(IEnumerable<FrameworkElement> elements, FrameworkElement container)
    {
        var bounds = elements.Select(element => element.TransformToAncestor(container)
            .TransformBounds(new Rect(element.RenderSize))).ToArray();
        for (var first = 0; first < bounds.Length; first++)
            for (var second = first + 1; second < bounds.Length; second++)
            {
                var intersection = Rect.Intersect(bounds[first], bounds[second]);
                Assert.True(intersection.IsEmpty || intersection.Width <= 0.5 || intersection.Height <= 0.5,
                    $"Items {first} and {second} overlap: {bounds[first]} and {bounds[second]}.");
            }
    }

    private static object Find(Window window, string name) => window is MainWindow main
        ? FindMain(main, name) : window.FindName(name) ?? throw new InvalidOperationException($"Missing control {name}");

    private static object FindMain(MainWindow window, string name) => window.FindName(name)
        ?? window.HomeView.FindName(name) ?? window.LibraryView.FindName(name) ?? window.DetailView.FindName(name)
        ?? (name == "DetailScroll" ? window.DetailView.DetailScroll : null)
        ?? throw new InvalidOperationException($"Missing control {name}");

    private static IEnumerable<DependencyObject> Descendants(DependencyObject parent)
    {
        for (var index = 0; index < VisualTreeHelper.GetChildrenCount(parent); index++)
        {
            var child = VisualTreeHelper.GetChild(parent, index);
            yield return child;
            foreach (var descendant in Descendants(child)) yield return descendant;
        }
    }

    private static void AssertExperienceRatingTemplate(MainWindow mainWindow)
    {
        var template = (DataTemplate)mainWindow.DetailView.Resources["ExpandedArchiveRecord"];
        var presenter = new ContentPresenter
        {
            ContentTemplate = template,
            Resources = mainWindow.HomeView.Resources,
            Width = 880
        };

        void Display(MediaExperience experience)
        {
            presenter.Content = new ExperienceArchiveCard { ArchiveNumber = 1, Experience = experience, IsExpanded = true };
            presenter.Measure(new Size(presenter.Width, double.PositiveInfinity));
            presenter.Arrange(new Rect(presenter.DesiredSize));
            presenter.UpdateLayout();
        }

        Grid Scores() => Assert.IsType<Grid>(template.FindName("DimensionScores", presenter));
        Grid RatingRow() => Assert.IsType<Grid>(template.FindName("ArchiveRatingRow", presenter));
        TextBlock IncompleteMessage() => Assert.IsType<TextBlock>(template.FindName("IncompleteRating", presenter));
        string[] Values() => Descendants(Scores()).OfType<TextBlock>()
            .Select(text => new TextRange(text.ContentStart, text.ContentEnd).Text).ToArray();

        Display(new MediaExperience
        {
            WorkId = "ui-rating",
            StartedOn = new DateOnly(2026, 8, 26),
            CompletedOn = new DateOnly(2026, 8, 28),
            ProgressEntryCount = 3,
            Allure = 3,
            Immersion = 5,
            Rationality = 4,
            Illumination = 4,
            Notes = "一段需要在较窄卡片中换行展示的完成总结，评分与日期也应完整留在卡片内。"
        });
        Assert.Equal(Visibility.Visible, RatingRow().Visibility);
        var rank = Assert.IsType<TextBlock>(template.FindName("ArchiveRankValue", presenter));
        Assert.True(rank.TransformToAncestor(presenter).TransformBounds(new Rect(rank.RenderSize)).Right
            <= Scores().TransformToAncestor(presenter).TransformBounds(new Rect(Scores().RenderSize)).Left);
        Assert.Equal(Visibility.Collapsed, IncompleteMessage().Visibility);
        Assert.Equal(["Allure", "3 / 3", "Immersion", "5 / 5", "Rationality", "4 / 5", "Illumination", "4 / 5"], Values());
        SaveSnapshot(presenter, "experience-ratings.png");

        var latestRecord = new ContentPresenter
        {
            ContentTemplate = (DataTemplate)mainWindow.DetailView.Resources["LatestArchiveRecord"],
            Content = new ExperienceArchiveCard
            {
                ArchiveNumber = 1, LatestLabel = "最近读完",
                Experience = new MediaExperience
                {
                    WorkId = "ui-rating", CompletedOn = new DateOnly(2026, 11, 7),
                    Allure = 2, Immersion = 3, Rationality = 3, Illumination = 4
                }
            },
            Width = 880
        };
        var latestSurface = new Border
        {
            Background = (Brush)mainWindow.FindResource("SurfaceBrush"),
            Padding = new Thickness(16),
            Child = latestRecord
        };
        latestSurface.Measure(new Size(latestRecord.Width + 32, double.PositiveInfinity));
        latestSurface.Arrange(new Rect(latestSurface.DesiredSize));
        latestSurface.UpdateLayout();
        SaveSnapshot(latestSurface, "reading-record-latest.png");

        presenter.Width = 650;
        presenter.Measure(new Size(presenter.Width, double.PositiveInfinity));
        presenter.Arrange(new Rect(presenter.DesiredSize));
        presenter.UpdateLayout();
        foreach (var name in new[] { "ArchiveNotes", "DimensionScores" })
        {
            var section = Assert.IsAssignableFrom<FrameworkElement>(template.FindName(name, presenter));
            Assert.True(section.ActualWidth > 0 && section.ActualHeight > 0, $"{name} must be rendered.");
            var bounds = section.TransformToAncestor(presenter).TransformBounds(new Rect(section.RenderSize));
            Assert.True(bounds.Left >= -0.5 && bounds.Right <= presenter.ActualWidth + 0.5,
                $"{name} overflows the archive card: bounds={bounds}, card width={presenter.ActualWidth}");
        }
        SaveSnapshot(presenter, "experience-ratings-narrow.png");

        Display(new MediaExperience { WorkId = "ui-rating", Allure = 3 });
        Assert.Equal(Visibility.Visible, RatingRow().Visibility);
        Assert.Equal(Visibility.Collapsed, IncompleteMessage().Visibility);
        Assert.Equal(["Allure", "3 / 3", "Immersion", "— / 5", "Rationality", "— / 5", "Illumination", "— / 5"], Values());
        SaveSnapshot(presenter, "experience-partial-rating.png");

        Display(new MediaExperience { WorkId = "ui-rating" });
        Assert.Equal(Visibility.Collapsed, RatingRow().Visibility);
        Assert.Equal(Visibility.Visible, IncompleteMessage().Visibility);
        Assert.Equal("未评分", IncompleteMessage().Text);

        Display(new MediaExperience { WorkId = "ui-rating", Allure = 1, Immersion = 2, Rationality = 3, Illumination = 4 });
        Assert.Equal(Visibility.Visible, Scores().Visibility);
        Assert.Equal(Visibility.Collapsed, IncompleteMessage().Visibility);
        Assert.Equal(["Allure", "1 / 3", "Immersion", "2 / 5", "Rationality", "3 / 5", "Illumination", "4 / 5"], Values());
    }

    private static void SaveSnapshot(FrameworkElement element, string fileName)
    {
        var directory = Environment.GetEnvironmentVariable("YIYE_UI_SNAPSHOT_DIR");
        if (string.IsNullOrWhiteSpace(directory))
        {
            directory = Environment.GetEnvironmentVariable("QUIETSHELF_UI_SNAPSHOT_DIR");
        }
        if (string.IsNullOrWhiteSpace(directory))
        {
            return;
        }

        Directory.CreateDirectory(directory);
        var bitmap = new RenderTargetBitmap(
            (int)Math.Ceiling(element.ActualWidth * 2),
            (int)Math.Ceiling(element.ActualHeight * 2),
            192, 192, PixelFormats.Pbgra32);
        bitmap.Render(element);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var stream = File.Create(Path.Combine(directory, fileName));
        encoder.Save(stream);
    }
}
