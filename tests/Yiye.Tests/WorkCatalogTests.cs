using Yiye.Models;
using Yiye.Operations;
using Yiye.Presentation;

namespace Yiye.Tests;

public sealed class WorkCatalogTests
{
    [Fact]
    public async Task IncrementalChangesMatchAReopenedLibraryIncludingActivityTies()
    {
        await using var fixture = await TempDatabase.CreateAsync();
        var library = new LibraryApplication(fixture.Database);
        var catalog = new WorkCatalog();
        var created = new DateTimeOffset(2026, 1, 1, 10, 0, 0, TimeSpan.FromHours(8));
        foreach (var id in new[] { "b", "a" })
            await library.AddWorkAsync(new MediaWork { Id = id, Title = id, Kind = "book", CreatedAt = created });
        catalog.Load(await library.Works.GetWorksAsync());

        async Task Apply(WorkChange change)
        {
            catalog.Update(change.WorkId, change.Work);
            var stored = await library.Works.GetWorksAsync();
            Assert.Equal(stored.Select(work => work.Id), catalog.Works.Select(work => work.Id));
        }

        var film = new MediaWork { Id = "c", Title = "a", Kind = "screen", CreatedAt = created.AddDays(1) };
        Assert.Null(catalog.FindDuplicate(film));
        await Apply(await library.AddWorkAsync(film));
        Assert.Equal("c", catalog.FindDuplicate(film)?.Id);
        Assert.Equal("c", catalog.Works[0].Id);
        var record = new MediaExperience { WorkId = "b", CompletedOn = new DateOnly(2026, 2, 1) };
        await Apply(await library.SaveCompletionAsync(record, editing: false));
        Assert.Equal("b", catalog.Works[0].Id);
        await Apply(await library.DeleteExperienceAsync(record));
        await Apply(await library.DeleteWorkAsync("c"));
        Assert.Equal(["a", "b"], catalog.Works.Select(work => work.Id));
    }

    [Fact]
    public async Task EditingCompletionToTheSameDayPreservesStoredCreationOrderAcrossOffsets()
    {
        await using var fixture = await TempDatabase.CreateAsync();
        var library = new LibraryApplication(fixture.Database);
        var catalog = new WorkCatalog();
        // Both were created on January 2 locally. In UTC, b falls on January 1.
        await library.AddWorkAsync(new MediaWork
        {
            Id = "a", Title = "A", Kind = "book", CreatedAt = new DateTimeOffset(2026, 1, 2, 0, 0, 0, TimeSpan.Zero)
        });
        await library.AddWorkAsync(new MediaWork
        {
            Id = "b", Title = "B", Kind = "book", CreatedAt = new DateTimeOffset(2026, 1, 2, 0, 30, 0, TimeSpan.FromHours(8))
        });
        var record = new MediaExperience { WorkId = "a", CompletedOn = new DateOnly(2026, 1, 3) };
        await library.SaveCompletionAsync(record, editing: false);
        catalog.Load(await library.Works.GetWorksAsync());
        Assert.Equal(["a", "b"], catalog.Works.Select(work => work.Id));

        var change = await library.SaveCompletionAsync(new MediaExperience
        {
            Id = record.Id, WorkId = record.WorkId, CompletedOn = new DateOnly(2026, 1, 2)
        }, editing: true);
        catalog.Update(change.WorkId, change.Work);

        var reloaded = await library.Works.GetWorksAsync();
        Assert.Equal(["b", "a"], reloaded.Select(work => work.Id));
        Assert.Equal(reloaded.Select(work => work.Id), catalog.Works.Select(work => work.Id));
    }

    [Fact]
    public async Task TagChangesReturnUpdatedSummariesScopedToTheRightKind()
    {
        await using var fixture = await TempDatabase.CreateAsync();
        var library = new LibraryApplication(fixture.Database);
        var book = new MediaWork { Title = "书", Kind = "book" };
        var film = new MediaWork { Title = "影视", Kind = "screen" };
        await library.AddWorkAsync(book);
        await library.AddWorkAsync(film);
        var tagged = await library.AttachTagAsync(book.Id, "社会学");
        var other = await library.AttachTagAsync(film.Id, "社会学");
        Assert.Equal(WorkChangeKind.Tags, tagged.Kind);
        var bookTag = Assert.Single(tagged.Work!.Tags);
        var screenTag = Assert.Single(other.Work!.Tags);
        Assert.NotEqual(bookTag.Id, screenTag.Id);
        await library.RenameTagAsync(bookTag.Id, "社会");
        Assert.Equal("社会学", Assert.Single((await library.Works.GetWorkAsync(film.Id))!.Tags).Name);
        var untagged = await library.DetachTagAsync(film.Id, screenTag.Id);
        Assert.Empty(untagged.Work!.Tags);
        await library.DeleteUnusedTagsAsync();
        Assert.Equal(bookTag.Id, Assert.Single(await library.Tags.GetSummariesAsync()).Tag.Id);
    }
}
