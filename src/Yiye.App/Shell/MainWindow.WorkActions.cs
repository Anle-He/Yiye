using System.Windows;
using Yiye.Models;
using Yiye.Operations;

namespace Yiye;

public partial class MainWindow
{
    private async void AddWork()
    {
        if (!_initialized || _busy) return;
        var fromThoughts = CurrentPage is LibraryPageKind.Thoughts or LibraryPageKind.WorkThoughts;
        var dialog = new AddWorkWindow { Owner = this };
        if (dialog.ShowDialog() != true || dialog.Work is not { } work) return;
        var existing = _catalog.FindDuplicate(work);
        if (existing is not null)
        {
            var choice = MessageBox.Show(this, $"打开已有的《{existing.Title}》？\n\n选「否」会另建同名作品。",
                "已有同名作品", MessageBoxButton.YesNoCancel, MessageBoxImage.Information);
            if (choice == MessageBoxResult.Yes) { await RunAsync(() => fromThoughts ? OpenThoughtsAsync(existing.Id) : OpenWorkAsync(existing.Id), "无法打开作品"); return; }
            if (choice != MessageBoxResult.No) return;
        }
        await MutateAsync(async () =>
        {
            var change = await _library.AddWorkAsync(work);
            await ApplyChangeAsync(change);
            if (fromThoughts) await OpenThoughtsAsync(work.Id);
            else await OpenWorkAsync(work.Id, change.Work);
        }, "无法添加作品");
    }

    private async void AddCompletion()
    {
        if (_busy || DetailPage.Work is not { } work) return;
        if (work.Kind == "book")
        {
            if (ReadingOverlay.IsVisible) return;
            ReadingPopover.Prepare(work.Id);
            ReadingOverlay.Visibility = Visibility.Visible;
            ReadingOverlayScroll.ScrollToTop();
            ReadingOverlay.UpdateLayout();
            ReadingPopover.Enter();
            return;
        }
        var dialog = new AddExperienceWindow(work.Id, work.Kind) { Owner = this };
        if (dialog.ShowDialog() != true || dialog.Experience is not { } experience) return;
        await SaveNewCompletionAsync(experience);
    }

    private void CloseReadingPopover()
    {
        ReadingOverlay.Visibility = Visibility.Collapsed;
        DetailPage.FocusCompletionAction();
    }

    private async void ConfirmReadingCompletion(MediaExperience experience)
    {
        if (_busy || !ReadingOverlay.IsVisible || DetailPage.Work?.Id != experience.WorkId) return;
        ReadingPopover.SetSaving(true);
        try { await SaveNewCompletionAsync(experience, reading: true); }
        finally { ReadingPopover.SetSaving(false); }
    }

    private Task SaveNewCompletionAsync(MediaExperience experience, bool reading = false) =>
        MutateAsync(async () =>
        {
            WorkChange change;
            try { change = await _library.SaveCompletionAsync(experience, editing: false); }
            catch (WorkRefreshException)
            {
                if (reading) CloseReadingPopover();
                throw;
            }
            catch
            {
                var saved = await _library.FindSavedCompletionAsync(experience);
                if (saved is null)
                {
                    if (!reading) throw;
                    ReadingPopover.SetSaving(false);
                    ReadingPopover.ShowSaveError();
                    return;
                }
                change = saved;
            }

            if (reading) ReadingOverlay.Visibility = Visibility.Collapsed;
            await RefreshCompletionAsync(change);
            if (reading && CurrentPage == LibraryPageKind.Detail && DetailPage.Work?.Id == experience.WorkId)
                DetailPage.FocusCompletionAction();
        }, "无法保存本次记录", disableWindow: !reading);

    private Task RefreshCompletionAsync(WorkChange change) => RunAsync(async () =>
    {
        await ApplyChangeAsync(change);
        if (CurrentPage == LibraryPageKind.Detail && DetailPage.Work?.Id == change.WorkId)
            DetailPage.ShowCompletionSaved();
    }, "记录已保存，页面刷新失败");

    private async void EditExperience(MediaExperience experience)
    {
        if (_busy || DetailPage.Work is not { } work) return;
        await MutateAsync(async () =>
        {
            var progress = await _library.Experiences.GetHistoricalProgressAsync(experience.Id);
            var dialog = new AddExperienceWindow(work.Id, work.Kind, experience, progress) { Owner = this };
            if (dialog.ShowDialog() != true) return;
            if (dialog.DeleteRequested)
            {
                var change = await _library.DeleteExperienceAsync(experience);
                await RunAsync(() => ApplyChangeAsync(change), "记录已删除，页面刷新失败");
            }
            else if (dialog.Experience is { } edited)
                await RefreshCompletionAsync(await _library.SaveCompletionAsync(edited, editing: true));
        }, "无法处理本次记录", disableWindow: false);
    }

    private async void EditWork()
    {
        if (_busy || DetailPage.Work is not { } work) return;
        var dialog = new AddWorkWindow(work) { Owner = this };
        if (dialog.ShowDialog() != true || dialog.Work is not { } edited) return;
        await MutateAsync(async () => await ApplyChangeAsync(await _library.EditWorkAsync(edited)), "无法更新作品");
    }

    private async void DeleteWork()
    {
        if (_busy || DetailPage.Work is not { } work) return;
        if (MessageBox.Show(this, $"删除《{work.Title}》及其阅读或观看记录、进度、思绪和封面？\n\n删除后无法恢复。",
            "删除作品", MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes) return;
        await MutateAsync(async () => await ApplyChangeAsync(await _library.DeleteWorkAsync(work.Id)), "无法删除作品");
    }

    private async void ManageCovers()
    {
        if (_busy || DetailPage.Work is not { } work) return;
        var dialog = new ManageCoversWindow(_library.Covers, work) { Owner = this };
        dialog.ShowDialog();
        if (dialog.HasChanges)
            await MutateAsync(async () => await ApplyChangeAsync(await _library.CoversChangedAsync(work.Id)), "无法刷新封面");
    }

    private async void ChangePrimaryCover(WorkCover cover)
    {
        if (_busy || DetailPage.Work?.Id != cover.WorkId) return;
        await MutateAsync(async () =>
        {
            var change = await _library.SetPrimaryCoverAsync(cover.WorkId, cover.Id);
            await RunAsync(() => ApplyChangeAsync(change), "主封面已保存，页面刷新失败");
        }, "无法更换主封面");
    }
}
