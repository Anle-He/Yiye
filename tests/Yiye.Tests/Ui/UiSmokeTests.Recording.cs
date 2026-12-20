using System.Runtime.ExceptionServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Yiye.Controls;
using Yiye.Models;
using Yiye.Operations;

namespace Yiye.Tests;

public sealed partial class UiSmokeTests
{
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
            AssertReadingDatePicker(reading, readingDate, allure);
            readingDate.SelectedDate = null;
            allure.Value = 2;
            Assert.False(ratingStatus.IsVisible);
            ClickVisible(saveReading);
            var dateError = (TextBlock)reading.FindName("DateError");
            reading.UpdateLayout();
            Assert.True(dateError.IsVisible);
            TextBlock DimensionLabel(string name) => Assert.Single(Descendants(reading).OfType<TextBlock>(),
                text => new TextRange(text.ContentStart, text.ContentEnd).Text == name);
            AssertNoOverlap([readingDate, dateError, DimensionLabel("Allure"), allure], reading);
            Assert.True(allure.IsVisible);
            Assert.Equal(2, allure.Score);
            Assert.Empty(library.Experiences.GetExperiencesAsync(work.Id).GetAwaiter().GetResult());

            readingDate.SelectedDate = new DateTime(2026, 10, 1);
            Assert.False(dateError.IsVisible);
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
            AssertWheelCentered(allure);
            SaveSnapshot(window, "reading-rating-popover.png");
            readingDate.SelectedDate = null;
            ClickVisible(saveReading);
            reading.UpdateLayout();
            Assert.True(dateError.IsVisible && ratingStatus.IsVisible);
            AssertNoOverlap([readingDate, dateError, DimensionLabel("Allure"), allure, ratingStatus, DimensionLabel("Rationality")], reading);
            readingDate.SelectedDate = new DateTime(2026, 10, 1);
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
            var results = (Panel)window.LibraryView.FindName("WorkList");
            Assert.True(results.IsVisible);
            ClickVisible(Assert.Single(WorkTiles(results)));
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
                DrainDispatcher(dialog.Dispatcher);
                ClickVisible(save);
                Assert.True(dialog.IsVisible, "A second save must not accept the previous date.");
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
                var editor = Assert.IsType<DatePickerTextBox>(date.Template.FindName("PART_TextBox", date));
                Assert.True(editor.Focus());
                editor.Text = "2026-10-04";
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

    private static void AssertReadingDatePicker(ReadingCompletionPopover reading, DatePicker picker, RatingWheel allure)
    {
        SettleAnimations();
        var frame = (FrameworkElement)VisualTreeHelper.GetParent(reading);
        SaveSnapshot(frame, "reading-date.png");
        var calendarButton = Assert.IsType<Button>(picker.Template.FindName("PART_Button", picker));
        var editor = Assert.IsType<DatePickerTextBox>(picker.Template.FindName("PART_TextBox", picker));
        var close = (Button)reading.FindName("CancelButton");
        var label = Assert.Single(Descendants(calendarButton).OfType<TextBlock>(), text => text.Text == "读完日期");
        Assert.True(label.FontSize >= 16 && editor.FontSize >= 18);

        Rect Bounds(FrameworkElement element) => element.TransformToAncestor(reading).TransformBounds(new Rect(element.RenderSize));
        var trigger = Bounds(calendarButton);
        Assert.True(trigger.Width >= 80 && trigger.Height >= 36);
        var hit = reading.InputHitTest(new Point(trigger.Left + trigger.Width / 2, trigger.Top + 4));
        Assert.True(hit == calendarButton || hit is UIElement child && calendarButton.IsAncestorOf(child));
        Assert.True(Bounds(editor).Height >= 36);
        Assert.True(Bounds(close).Left - Bounds(picker).Right >= 16);
        AssertNoOverlap([calendarButton, editor, close, allure], reading);

        // Use a two-digit month and day to exercise the wider calendar header.
        picker.SelectedDate = new DateTime(2026, 12, 19);
        ClickVisible(calendarButton);
        DrainDispatcher(reading.Dispatcher);
        Assert.True(picker.IsDropDownOpen);
        var popup = Assert.IsType<Popup>(picker.Template.FindName("PART_Popup", picker));
        var calendar = Assert.IsType<Calendar>(popup.Child);
        Assert.True(calendar.IsVisible);
        // The calendar lives in its own popup window, outside the dial's visual tree.
        var calendarRight = reading.PointFromScreen(calendar.PointToScreen(new Point(calendar.ActualWidth, 0))).X;
        var gap = Bounds(close).Left - calendarRight;
        Assert.True(gap >= 16, $"The open calendar must clear the close button. Gap: {gap:F1} DIP.");
        SaveSnapshot((FrameworkElement)VisualTreeHelper.GetParent(calendar), "reading-calendar.png");
        calendar.SelectedDate = new DateTime(2025, 12, 28);
        Assert.Equal(calendar.SelectedDate, picker.SelectedDate);
        picker.IsDropDownOpen = false;
        DrainDispatcher(reading.Dispatcher);
        Assert.True(editor.ViewportWidth > 0 && editor.ExtentWidth <= editor.ViewportWidth + 0.5);

        Assert.True(editor.Focus());
        editor.Text = "2025-02-30";
        Assert.True(allure.Focus());
        DrainDispatcher(reading.Dispatcher);
        Assert.Null(picker.SelectedDate);
        var error = (TextBlock)reading.FindName("DateError");
        Assert.True(error.IsVisible);
        SaveSnapshot(frame, "reading-date-invalid.png");
        Assert.True(editor.Focus());
        editor.Text = "2025-02-28";
        Assert.True(allure.Focus());
        Assert.Equal(new DateTime(2025, 2, 28), picker.SelectedDate);
        Assert.False(error.IsVisible);
    }

    private static void AssertInvalidCompletionDateIsRejected(AddExperienceWindow window)
    {
        var picker = (DatePicker)window.FindName("CompletedOnPicker");
        var original = picker.SelectedDate;
        var editor = Assert.IsType<DatePickerTextBox>(picker.Template.FindName("PART_TextBox", picker));
        var save = (Button)window.FindName("SaveButton");
        Assert.True(editor.Focus());
        editor.Text = "2025-02-30";
        Assert.True(save.Focus());
        ClickVisible(save);
        DrainDispatcher(window.Dispatcher);
        ClickVisible(save);
        Assert.Null(window.Experience);
        Assert.Null(picker.SelectedDate);
        Assert.True(((TextBlock)window.FindName("DateError")).IsVisible);
        picker.SelectedDate = original;
        Assert.False(((TextBlock)window.FindName("DateError")).IsVisible);
    }

    private static void AssertEditedRatingsAreSaved(AddExperienceWindow window)
    {
        Exception? failure = null;
        window.Dispatcher.BeginInvoke(DispatcherPriority.ContextIdle, new Action(() =>
        {
            try
            {
                Assert.True(((TextBox)Find(window, "NotesBox")).IsVisible);
                AssertInvalidCompletionDateIsRejected(window);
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

    private static void AssertWheelCentered(RatingWheel wheel)
    {
        var digits = Assert.IsType<StackPanel>(wheel.Template.FindName("PART_Digits", wheel));
        var selectedDigit = Assert.IsType<Border>(digits.Children[(int)wheel.Value]);
        var center = selectedDigit.TranslatePoint(new Point(0, selectedDigit.ActualHeight / 2), wheel);
        Assert.InRange(center.Y - wheel.ActualHeight / 2, -1, 1);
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
}
