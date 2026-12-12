using Yiye.Data;
using Yiye.Models;

namespace Yiye.Operations;

public enum WorkChangeKind { Metadata, Experiences, Covers, Thoughts, Removed }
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
    private async Task<WorkChange> ChangeAsync(string workId, WorkChangeKind kind, Func<Task> action)
    {
        await _writes.WaitAsync();
        try
        {
            await action();
            var work = kind is WorkChangeKind.Removed or WorkChangeKind.Thoughts ? null : await Works.GetWorkAsync(workId);
            return new(workId, kind, work);
        }
        finally { _writes.Release(); }
    }
}
