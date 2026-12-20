using System.Windows;
using Yiye.Models;
using Yiye.Operations;

namespace Yiye;

public partial class MainWindow
{
    private bool _dashboardDirty;

    private async Task RefreshDashboardAsync()
    {
        DashboardPage.Render(_catalog.Works, await _library.LoadDashboardAsync());
        _dashboardDirty = false;
    }

    private void PresentCatalog()
    {
        _renderedThoughtsQuery = null;
        LibraryPage.SetWorks(_catalog.Works);
        ThoughtsPage.SetWorks(_catalog.Works);
    }

    public async Task ApplyChangeAsync(WorkChange change)
    {
        if (change.Kind == WorkChangeKind.Thoughts)
            _renderedThoughtsQuery = null;
        else
        {
            _catalog.Update(change.WorkId, change.Work);
            if (change.Kind is WorkChangeKind.Removed or WorkChangeKind.Metadata or WorkChangeKind.Tags)
                await RefreshTagCatalogAsync();
            PresentCatalog();
            if (change.Kind == WorkChangeKind.Covers && change.Work is { } updated)
                DashboardPage.UpdateCover(updated);
            else if (change.Kind != WorkChangeKind.Tags)
                _dashboardDirty = true;
            if (_dashboardDirty && CurrentPage == LibraryPageKind.Home) await RefreshDashboardAsync();
        }

        if (CurrentPage == LibraryPageKind.Thoughts)
        {
            await RefreshThoughtsAsync();
            return;
        }
        if (_navigation.WorkId != change.WorkId) return;
        if (CurrentPage == LibraryPageKind.WorkThoughts)
        {
            if (change.Kind == WorkChangeKind.Removed) await ShowThoughtsAsync();
            else await OpenThoughtsAsync(change.WorkId);
            return;
        }
        if (CurrentPage != LibraryPageKind.Detail) return;
        switch (change.Kind)
        {
            case WorkChangeKind.Removed:
                await ShowHomeAsync();
                break;
            case WorkChangeKind.Tags when change.Work is { } tagged:
                DetailPage.RenderTags(tagged, _tags);
                break;
            case WorkChangeKind.Covers when change.Work is { } work:
                var version = _navigation.Version;
                var covers = await _library.Covers.GetCoversAsync(work.Id);
                if (_navigation.Version == version) DetailPage.RenderCovers(work, covers);
                break;
            case WorkChangeKind.Thoughts:
                break;
            default:
                await OpenWorkAsync(change.WorkId, change.Work);
                break;
        }
    }

    private async Task RefreshTagCatalogAsync()
    {
        _tags = await _library.Tags.GetSummariesAsync();
        LibraryPage.SetTagCatalog(_tags);
        SettingsPage.RenderTags(_tags);
    }

    private async void AddWorkTag(string name, TagSeal? seal)
    {
        if (DetailPage.Work is not { } work) return;
        await MutateAsync(async () =>
        {
            await ApplyChangeAsync(await _library.AttachTagAsync(work.Id, name, seal));
            DetailPage.CloseTagEditor();
        }, "无法添加标签");
    }

    private async void ChangeWorkTagSeal(WorkTag tag, TagSeal seal)
    {
        await UpdateTagsAsync(() => _library.SetTagSealAsync(tag.Id, seal), "无法更换印样");
        if (DetailPage.Work is { } work && _catalog.Works.FirstOrDefault(item => item.Id == work.Id) is { } current)
            DetailPage.RenderTags(current, _tags);
    }

    private async void RemoveWorkTag(WorkTag tag)
    {
        if (DetailPage.Work is not { } work) return;
        await MutateAsync(async () =>
        {
            await ApplyChangeAsync(await _library.DetachTagAsync(work.Id, tag.Id));
        }, "无法移除标签");
    }

    private async void RenameWorkTag(WorkTag tag, string name, TagSeal seal) =>
        await UpdateTagsAsync(() => name == tag.Name
            ? _library.SetTagSealAsync(tag.Id, seal)
            : _library.RenameTagAsync(tag.Id, name, seal), "无法修改标签");

    private async void MoveWorkTag(WorkTag tag, int offset)
    {
        await UpdateTagsAsync(() => _library.MoveTagAsync(tag.Id, offset), "无法调整标签顺序", reloadWorks: false);
        SettingsPage.FocusMovedTag(tag, offset);
    }

    private async void MergeWorkTag(WorkTag source, WorkTag target) =>
        await UpdateTagsAsync(() => _library.MergeTagsAsync(source.Id, target.Id), "无法合并标签");

    private async void DeleteWorkTag(WorkTag tag)
    {
        var answer = MessageBox.Show(this, $"确定删除标签「{tag.Name}」？\n\n仅移除标签及关联，作品本身不受影响。",
            "删除标签", MessageBoxButton.YesNo, MessageBoxImage.Warning);
        if (answer != MessageBoxResult.Yes) return;
        await UpdateTagsAsync(() => _library.DeleteTagAsync(tag.Id), "无法删除标签");
    }

    private async void CleanUnusedWorkTags() =>
        await UpdateTagsAsync(_library.DeleteUnusedTagsAsync, "无法清理空标签", reloadWorks: false);

    private Task UpdateTagsAsync(Func<Task> update, string errorTitle, bool reloadWorks = true) =>
        MutateAsync(async () =>
        {
            await update();
            if (reloadWorks) await ReloadWorksAndTagsAsync();
            else await RefreshTagCatalogAsync();
        }, errorTitle);

    private async Task ReloadWorksAndTagsAsync()
    {
        _catalog.Load(await _library.Works.GetWorksAsync());
        await RefreshTagCatalogAsync();
        PresentCatalog();
    }
}
