using Yiye.Data;
using Yiye.Models;

namespace Yiye.Operations;

public enum WorkChangeKind { Metadata, Experiences, Covers, Thoughts, Removed, Tags }
public sealed record WorkChange(string WorkId, WorkChangeKind Kind, MediaWork? Work);
public sealed record WorkDetail(MediaWork Work, IReadOnlyList<WorkCover> Covers, IReadOnlyList<MediaExperience> Experiences);

public sealed class LibraryApplication
{
    private readonly Database _database;
    private readonly SemaphoreSlim _writes = new(1, 1);
    public LibraryApplication(Database database)
    {
        _database = database;
        Covers = new(database);
        Works = new(database);
        Experiences = new(database);
        Dashboard = new(database);
        Thoughts = new(database);
        Tags = new(database);
    }
    public WorkRepository Works { get; }
    public ExperienceRepository Experiences { get; }
    public CoverRepository Covers { get; }
    public string DatabasePath => _database.DatabasePath;
    public DashboardQueries Dashboard { get; }
    public ThoughtsRepository Thoughts { get; }
    public TagRepository Tags { get; }
    public Task InitializeAsync() => _database.InitializeAsync();
    public async Task<WorkDetail?> LoadWorkAsync(string workId)
    {
        var work = await Works.GetWorkAsync(workId);
        return work is null ? null : await LoadWorkAsync(work);
    }

    public async Task<WorkDetail> LoadWorkAsync(MediaWork work)
    {
        var covers = await Covers.GetCoversAsync(work.Id);
        var experiences = await Experiences.GetExperiencesAsync(work.Id);
        return new(work, covers, experiences);
    }
    public Task<DashboardShowcase> LoadDashboardAsync() => Dashboard.GetDashboardShowcaseAsync();
    public Task<WorkChange> AddWorkAsync(MediaWork work) => ChangeAsync(work.Id, WorkChangeKind.Metadata, () => Works.AddWorkAsync(work));
    public Task<WorkChange> EditWorkAsync(MediaWork work) => ChangeAsync(work.Id, WorkChangeKind.Metadata, () => Works.UpdateWorkMetadataAsync(work));
    public Task<WorkChange> SaveCompletionAsync(MediaExperience experience, bool editing)
    {
        if (experience.CompletedOn is null) throw new InvalidOperationException("请选择完成日期。");
        return ChangeAsync(experience.WorkId, WorkChangeKind.Experiences,
            () => editing ? Experiences.UpdateExperienceAsync(experience) : Experiences.AddExperienceAsync(experience));
    }

    internal async Task<WorkChange?> FindSavedReadingAsync(MediaExperience experience)
    {
        // A refresh can fail after the insert committed. The draft ID also stays
        // stable across retries, so an uncertain outcome cannot add duplicates.
        try
        {
            var saved = await Experiences.GetExperiencesAsync(experience.WorkId);
            if (saved.Any(item => item.Id == experience.Id))
                return new WorkChange(experience.WorkId, WorkChangeKind.Experiences, await Works.GetWorkAsync(experience.WorkId));
        }
        catch { }
        return null;
    }

    public Task<WorkChange> DeleteExperienceAsync(MediaExperience experience) => ChangeAsync(experience.WorkId,
        WorkChangeKind.Experiences, () => Experiences.DeleteExperienceAsync(experience.Id, experience.WorkId));
    public Task<WorkChange> DeleteWorkAsync(string workId) => ChangeAsync(workId, WorkChangeKind.Removed, () => Works.DeleteWorkAsync(workId));
    public Task<WorkChange> SaveOriginAsync(string workId, string? origin) => ChangeAsync(workId,
        WorkChangeKind.Thoughts, () => Thoughts.SaveOriginAsync(workId, origin));
    public Task<WorkChange> SaveThoughtNoteAsync(ThoughtNote note, bool editing) => ChangeAsync(note.WorkId,
        WorkChangeKind.Thoughts, () => editing ? Thoughts.UpdateNoteAsync(note) : Thoughts.AddNoteAsync(note));
    public Task<WorkChange> DeleteThoughtNoteAsync(ThoughtNote note) => ChangeAsync(note.WorkId,
        WorkChangeKind.Thoughts, () => Thoughts.DeleteNoteAsync(note.Id, note.WorkId));
    public async Task<WorkChange> CoversChangedAsync(string workId) => new(workId, WorkChangeKind.Covers, await Works.GetWorkAsync(workId));

    public Task<WorkChange> AttachTagAsync(string workId, string name) =>
        ChangeAsync(workId, WorkChangeKind.Tags, () => Tags.AttachAsync(workId, name));

    public Task<WorkChange> DetachTagAsync(string workId, string tagId) =>
        ChangeAsync(workId, WorkChangeKind.Tags, () => Tags.DetachAsync(workId, tagId));

    public Task RenameTagAsync(string tagId, string name) => WriteAsync(() => Tags.RenameAsync(tagId, name));
    public Task MergeTagsAsync(string sourceId, string targetId) => WriteAsync(() => Tags.MergeAsync(sourceId, targetId));
    public Task DeleteTagAsync(string tagId) => WriteAsync(() => Tags.DeleteAsync(tagId));
    public Task DeleteUnusedTagsAsync() => WriteAsync(() => Tags.DeleteUnusedAsync());

    public Task<WorkChange> SetPrimaryCoverAsync(string workId, string coverId) =>
        ChangeAsync(workId, WorkChangeKind.Covers, () => Covers.SetPrimaryCoverAsync(workId, coverId));

    private Task<WorkChange> ChangeAsync(string workId, WorkChangeKind kind, Func<Task> action) =>
        WriteAsync(async () =>
        {
            await action();
            var work = kind is WorkChangeKind.Removed or WorkChangeKind.Thoughts ? null : await Works.GetWorkAsync(workId);
            return new WorkChange(workId, kind, work);
        });

    private Task WriteAsync(Func<Task> action) => WriteAsync(async () =>
    {
        await action();
        return true;
    });

    private async Task<T> WriteAsync<T>(Func<Task<T>> action)
    {
        await _writes.WaitAsync();
        try { return await action(); }
        finally { _writes.Release(); }
    }
}
