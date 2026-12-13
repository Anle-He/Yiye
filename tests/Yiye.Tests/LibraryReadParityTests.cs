using Yiye.Data;
using Yiye.Models;

namespace Yiye.Tests;

public sealed class LibraryReadParityTests
{
    [Fact]
    public async Task DesktopAndMcpShareLatestNoteAndKeepTheirReadingAndPagingOrder()
    {
        await using var context = await TempDatabase.CreateAsync();
        var thoughts = new ThoughtsRepository(context.Database);
        var queries = new McpLibraryQueries(Database.OpenReadOnly(context.Database.DatabasePath));
        var book = new MediaWork { Kind = "book", Title = "岛屿来信" };
        var film = new MediaWork { Kind = "screen", Title = "岛屿来信" };
        await context.Works.AddWorkAsync(book);
        await context.Works.AddWorkAsync(film);
        await thoughts.SaveOriginAsync(film.Id, "只写缘起");
        var time = new DateTimeOffset(2026, 6, 1, 12, 0, 0, TimeSpan.Zero);
        foreach (var (id, day, created) in new[] { ("b", 5, 1), ("c", 5, 1), ("a", 1, 8) })
        {
            await thoughts.AddNoteAsync(new ThoughtNote
            {
                WorkId = book.Id, Id = id, Content = $"第 {id} 则", Location = $"位置 {id}",
                LoggedOn = new DateOnly(2026, 6, day), CreatedAt = time.AddDays(created), UpdatedAt = time.AddDays(created)
            });
        }

        var desktop = await thoughts.GetSummariesAsync();
        var summary = Assert.Single(await queries.SearchThoughtsAsync(null, "book", null, null, 10, 0));
        Assert.Equal(3, summary.NoteCount);
        Assert.Equal("第 c 则", summary.Content);
        Assert.Equal("位置 c", summary.Location);
        Assert.Equal(new DateOnly(2026, 6, 5), summary.LoggedOn);
        Assert.Equal(desktop.Single(row => row.Work.Id == book.Id).LatestNote, summary.Content);
        var origin = Assert.Single(await queries.SearchThoughtsAsync(null, "screen", null, null, 10, 0));
        Assert.Equal("只写缘起", origin.Origin);
        Assert.Null(origin.Content);
        Assert.Equal(0, origin.NoteCount);

        var chronological = (await thoughts.GetWorkThoughtsAsync(book.Id))!.Notes;
        Assert.Equal(["a", "b", "c"], chronological.Select(note => note.Id));
        var first = (await queries.GetWorkThoughtsAsync(book.Id, 2, 0))!.Notes;
        var second = (await queries.GetWorkThoughtsAsync(book.Id, 2, 2))!.Notes;
        Assert.Equal(2, first.Count);
        Assert.Single(second);
        Assert.Equal(chronological.Reverse().Select(note => note.Id), first.Concat(second).Select(note => note.Id));

        await thoughts.DeleteNoteAsync("c", book.Id);
        Assert.Equal("第 b 则", Assert.Single(await queries.SearchThoughtsAsync(null, "book", null, null, 1, 0)).Content);
        await thoughts.SaveOriginAsync(film.Id, null);
        Assert.Empty(await queries.SearchThoughtsAsync(null, "screen", null, null, 10, 0));
    }

    [Fact]
    public async Task DesktopSearchOverviewAndSingleWorkAgreeOnTagsAndDisplayedRating()
    {
        await using var context = await TempDatabase.CreateAsync();
        var tags = new TagRepository(context.Database);
        var queries = new McpLibraryQueries(Database.OpenReadOnly(context.Database.DatabasePath));
        var book = new MediaWork { Kind = "book", Title = "岛屿来信" };
        var film = new MediaWork { Kind = "screen", Title = "岛屿来信" };
        await context.Works.AddWorkAsync(book);
        await context.Works.AddWorkAsync(film);
        await tags.AttachAsync(book.Id, "随笔");
        await tags.AttachAsync(book.Id, "远行");
        await tags.AttachAsync(film.Id, "远行");
        await context.Experiences.AddExperienceAsync(new MediaExperience
        {
            WorkId = book.Id, Allure = 3, Immersion = 4, Rationality = 4, Illumination = 5,
            CompletedOn = new DateOnly(2026, 12, 5)
        });

        var work = (await context.Works.GetWorkAsync(book.Id))!;
        var result = Assert.Single(await queries.SearchWorksAsync(null, "book", null, null, null, null, "rating", 10, 0, "远行"));
        var top = Assert.Single((await queries.GetOverviewAsync()).TopBooks);
        var single = (await queries.GetWorkSummaryAsync(book.Id))!;
        foreach (var reading in new[] { result, top, single })
        {
            Assert.Equal(work.Id, reading.Id);
            Assert.Equal(work.AggregateRank, reading.AggregateRank);
            Assert.Equal(work.LatestActivityOn, reading.LatestActivityOn);
            Assert.Equal(work.Tags.Select(tag => tag.Name), reading.Tags);
        }
        Assert.Equal(["远行"], (await queries.GetWorkSummaryAsync(film.Id))!.Tags);
    }
}
