using System.Globalization;
using Microsoft.Data.Sqlite;
using Yiye.Data;
using Yiye.Models;
using Yiye.Operations;
using Yiye.Presentation;

namespace Yiye.Tests;

public sealed class LibraryApplicationTests
{
    [Fact]
    public async Task CompletionChangesRefreshTheAffectedWorkAndPreserveHistory()
    {
        await using var context = await TempDatabase.CreateAsync();
        var library = new LibraryApplication(context.Database);
        var work = new MediaWork { Title = "record", Kind = "book" };
        var added = await library.AddWorkAsync(work);
        Assert.Equal(work.Id, added.WorkId);
        var active = new MediaExperience { WorkId = work.Id, StartedOn = new DateOnly(2026, 1, 1), Notes = "note" };
        await context.Experiences.AddExperienceAsync(active);
        await context.SeedHistoricalProgressAsync(active.Id, new DateOnly(2026, 1, 2));
        var completed = new MediaExperience
        {
            Id = active.Id,
            WorkId = work.Id,
            StartedOn = active.StartedOn,
            CompletedOn = new DateOnly(2026, 1, 3),
            Notes = active.Notes,
            Allure = 3,
            Immersion = 5,
            Rationality = 5,
            Illumination = 5,
            CreatedAt = active.CreatedAt
        };
        var change = await library.SaveCompletionAsync(completed, editing: true);
        Assert.Equal(WorkChangeKind.Experiences, change.Kind);
        Assert.Equal(1, change.Work!.ExperienceCount);
        Assert.Equal(3.9, change.Work.AggregateRank);
        Assert.Equal("completed", change.Work.Status);
        var detail = Assert.IsType<WorkDetail>(await library.LoadWorkAsync(work.Id));
        Assert.Equal(active.Id, Assert.Single(detail.Experiences).Id);
        Assert.Equal(1, detail.Experiences[0].ProgressEntryCount);
        Assert.Equal(work.Id, Assert.Single((await library.LoadDashboardAsync()).CompletedWorks).WorkId);
        var deletion = await library.DeleteExperienceAsync(completed);
        Assert.Equal(0, deletion.Work!.ExperienceCount);
        Assert.Null(deletion.Work.AggregateRank);
        Assert.Empty(await library.Experiences.GetHistoricalProgressAsync(active.Id));
    }

    [Fact]
    public async Task CompletionWritesAreSerializedWithoutLosingRecords()
    {
        await using var context = await TempDatabase.CreateAsync();
        var library = new LibraryApplication(context.Database);
        var work = new MediaWork { Title = "concurrent", Kind = "screen" };
        await library.AddWorkAsync(work);
        await Task.WhenAll(Enumerable.Range(1, 8).Select(day => Task.Run(() => library.SaveCompletionAsync(
            new MediaExperience { WorkId = work.Id, CompletedOn = new DateOnly(2026, 1, day) }, editing: false))));
        Assert.Equal(8, (await library.Works.GetWorkAsync(work.Id))!.ExperienceCount);
        var removed = await library.DeleteWorkAsync(work.Id);
        Assert.Equal(WorkChangeKind.Removed, removed.Kind);
        Assert.Null(removed.Work);
        Assert.Null(await library.LoadWorkAsync(work.Id));
    }

    [Fact]
    public async Task InvalidCompletionNeverCreatesARecord()
    {
        await using var context = await TempDatabase.CreateAsync();
        var library = new LibraryApplication(context.Database);
        var work = new MediaWork { Title = "validation", Kind = "book" };
        await library.AddWorkAsync(work);
        await Assert.ThrowsAsync<InvalidOperationException>(() => library.SaveCompletionAsync(new MediaExperience { WorkId = work.Id }, editing: false));
        Assert.Empty(await library.Experiences.GetExperiencesAsync(work.Id));
    }

    [Theory]
    [InlineData("fa-IR")]
    [InlineData("th-TH")]
    public async Task CompletionDatesRoundTripAcrossWindowsCalendars(string culture)
    {
        await using var context = await TempDatabase.CreateAsync();
        var library = new LibraryApplication(context.Database);
        var work = new MediaWork { Title = "日历", Kind = "screen" };
        await library.AddWorkAsync(work);
        var day = new DateOnly(2024, 5, 20);
        var original = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo(culture);
            var watch = new MediaExperience { WorkId = work.Id, StartedOn = day.AddDays(-1), CompletedOn = day };
            var added = await library.SaveCompletionAsync(watch, editing: false);
            Assert.Equal(day, added.Work!.LatestActivityOn);
            await library.SaveCompletionAsync(new MediaExperience
            {
                Id = watch.Id, WorkId = work.Id, StartedOn = day, CompletedOn = day.AddDays(1)
            }, editing: true);
        }
        finally { CultureInfo.CurrentCulture = original; }

        var stored = Assert.Single(await library.Experiences.GetExperiencesAsync(work.Id));
        Assert.Equal(day, stored.StartedOn);
        Assert.Equal(day.AddDays(1), stored.CompletedOn);
        var mcp = new McpLibraryQueries(Database.OpenReadOnly(context.Database.DatabasePath));
        Assert.Single(await mcp.SearchRecordsAsync(null, null, true, day.AddDays(1), day.AddDays(1), null, 10, 0));
    }

    [Fact]
    public async Task AFailedRefreshAfterSavingAWatchReportsTheCommitAndKeepsOneRecord()
    {
        await using var context = await TempDatabase.CreateAsync();
        var library = new LibraryApplication(context.Database);
        var film = new MediaWork { Title = "重试", Kind = "screen" };
        await library.AddWorkAsync(film);
        var watch = new MediaExperience { WorkId = film.Id, CompletedOn = new DateOnly(2026, 3, 1) };
        await using var connection = new SqliteConnection(context.Database.ConnectionString);
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = "UPDATE works SET created_at = 'bad timestamp';";
        await command.ExecuteNonQueryAsync();

        var failure = await Assert.ThrowsAsync<WorkRefreshException>(() => library.SaveCompletionAsync(watch, editing: false));
        Assert.IsType<FormatException>(failure.InnerException);
        Assert.Equal(watch.Id, Assert.Single(await library.Experiences.GetExperiencesAsync(film.Id)).Id);
    }

    [Fact]
    public async Task MissingRecordCannotReportSuccessOrTouchTheWork()
    {
        await using var context = await TempDatabase.CreateAsync();
        var library = new LibraryApplication(context.Database);
        var work = new MediaWork { Title = "已删除的记录", Kind = "book", UpdatedAt = DateTimeOffset.UnixEpoch };
        await library.AddWorkAsync(work);
        var missing = new MediaExperience { WorkId = work.Id, CompletedOn = new DateOnly(2026, 1, 2) };
        await Assert.ThrowsAsync<InvalidOperationException>(() => library.SaveCompletionAsync(missing, editing: true));
        await Assert.ThrowsAsync<InvalidOperationException>(() => library.DeleteExperienceAsync(missing));
        Assert.Equal(work.UpdatedAt, (await library.Works.GetWorkAsync(work.Id))!.UpdatedAt);
    }

    [Fact]
    public void AuthorShelfMatchesOnlyThatAuthorUntilTheNextGlobalSearch()
    {
        var tag = new WorkTag("id", "鲁迅", "book");
        MediaWork[] works = [
            new() { Title = "呐喊", Kind = "book", Author = " 鲁迅 ", Tags = [tag] },
            new() { Title = "鲁迅传", Kind = "book", Author = "许寿裳" },
            new() { Title = "其他书", Kind = "book", Author = "甲", Tags = [tag] }
        ];
        var selection = new LibrarySelection();
        selection.SetFilter("book", "鲁迅", exactAuthor: true);
        Assert.Equal("呐喊", Assert.Single(selection.Filter(works)).Title);
        selection.ToggleTag(tag);
        Assert.Equal("呐喊", Assert.Single(selection.Filter(works)).Title);
        selection.ClearTags();
        selection.SetFilter("all", "鲁迅");
        Assert.Equal(3, selection.Filter(works).Count);
    }

    [Fact]
    public void LibraryFilterPreservesMonthUntilTheFilterChanges()
    {
        var selection = new LibrarySelection();
        selection.SetFilter("book", "Writer");
        selection.Expand("2026-01");
        selection.SetFilter("book", " Writer ");
        Assert.Equal("2026-01", selection.ExpandedMonthKey);
        var book = new MediaWork { Title = "title", Author = "Writer", Kind = "book" };
        Assert.Same(book, Assert.Single(selection.Filter([book, new MediaWork { Title = "Writer", Kind = "screen" }])).Value);
        selection.SetFilter("screen", "Writer");
        Assert.Null(selection.ExpandedMonthKey);
        Assert.Empty(selection.Filter([book]));
    }
}
