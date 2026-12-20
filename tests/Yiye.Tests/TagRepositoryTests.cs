using Microsoft.Data.Sqlite;
using Yiye.Data;
using Yiye.Models;
using Yiye.Presentation;

namespace Yiye.Tests;

public sealed class TagRepositoryTests
{
    [Fact]
    public async Task VersionFiveLibraryGetsSealsOnceAndKeepsItsOriginalTagLinks()
    {
        await using var context = await TempDatabase.CreateAsync();
        var work = new MediaWork { Title = "旧藏", Kind = "book" };
        await context.Works.AddWorkAsync(work);
        var tags = new TagRepository(context.Database);
        await tags.AttachAsync(work.Id, "中国史/秦汉");
        var original = Assert.Single(await tags.GetSummariesAsync()).Tag;
        await using (var db = await new SqliteConnectionFactory(context.Database).OpenAsync())
        {
            await using var reset = db.CreateCommand();
            reset.CommandText = "ALTER TABLE tags DROP COLUMN seal; PRAGMA user_version = 5;";
            await reset.ExecuteNonQueryAsync();
        }

        await context.Database.InitializeAsync();
        var migrated = Assert.Single((await context.Works.GetWorkAsync(work.Id))!.Tags);
        Assert.Equal(original with { Seal = TagSeal.HanGate }, migrated);
        await tags.SetSealAsync(migrated.Id, TagSeal.Bamboo);
        await context.Database.InitializeAsync();
        Assert.Equal(TagSeal.Bamboo, Assert.Single(await tags.GetSummariesAsync()).Tag.Seal);
        await using var backup = new SqliteConnection(Database.OpenReadOnly(context.Database.MigrationBackupPath).ConnectionString);
        await backup.OpenAsync();
        await using var check = backup.CreateCommand();
        check.CommandText = "PRAGMA user_version;";
        Assert.Equal(5L, await check.ExecuteScalarAsync());
        check.CommandText = "SELECT tag_id FROM work_tags;";
        Assert.Equal(original.Id, await check.ExecuteScalarAsync());
    }

    [Fact]
    public async Task SealBelongsToOneTagAcrossWorksAndSurvivesRenameAndMerge()
    {
        await using var context = await TempDatabase.CreateAsync();
        var tags = new TagRepository(context.Database);
        var book = new MediaWork { Title = "一", Kind = "book" };
        var second = new MediaWork { Title = "二", Kind = "book" };
        var film = new MediaWork { Title = "三", Kind = "screen" };
        foreach (var work in new[] { book, second, film }) await context.Works.AddWorkAsync(work);
        await tags.AttachAsync(book.Id, "同名", TagSeal.Palace);
        await tags.AttachAsync(second.Id, "#同名", TagSeal.Book);
        await tags.AttachAsync(film.Id, "同名", TagSeal.Moon);
        var target = Assert.Single(await tags.GetSummariesAsync(), item => item.Tag.Kind == "book");
        Assert.Equal(TagSeal.Palace, target.Tag.Seal);
        await tags.SetSealAsync(target.Tag.Id, TagSeal.People);
        await tags.RenameAsync(target.Tag.Id, "同好");
        await tags.AttachAsync(second.Id, "其他", TagSeal.Bamboo);
        var other = Assert.Single(await tags.GetSummariesAsync(), item => item.Tag.Name == "其他");
        await tags.MergeAsync(other.Tag.Id, target.Tag.Id);

        var reopened = new Database(context.Database.DatabasePath, pooling: false);
        var works = await new WorkRepository(reopened).GetWorksAsync();
        Assert.All(works.Where(w => w.Kind == "book"), w =>
            Assert.Equal(target.Tag with { Name = "同好", Seal = TagSeal.People }, Assert.Single(w.Tags)));
        Assert.Equal(TagSeal.Moon, Assert.Single(works.Single(w => w.Id == film.Id).Tags).Seal);
        await Assert.ThrowsAsync<InvalidOperationException>(() => tags.SetSealAsync(other.Tag.Id, TagSeal.HanGate));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => tags.SetSealAsync(target.Tag.Id, (TagSeal)99));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => tags.AttachAsync(book.Id, "无效", (TagSeal)(-1)));
    }

    [Fact]
    public async Task MixedHashPrefixesNormalizeOnceAndCannotDisableAnExactTagFilter()
    {
        await using var context = await TempDatabase.CreateAsync();
        var tags = new TagRepository(context.Database);
        var first = new MediaWork { Title = "一", Kind = "book" };
        var second = new MediaWork { Title = "二", Kind = "book" };
        await context.Works.AddWorkAsync(first);
        await context.Works.AddWorkAsync(second);
        await tags.AttachAsync(first.Id, "#  ＃\t#史");
        var name = Assert.Single(await tags.GetSummariesAsync()).Tag.Name;
        Assert.Equal("史", name);
        await tags.AttachAsync(second.Id, name);
        Assert.Equal(2, Assert.Single(await tags.GetSummariesAsync()).WorkCount);
        await Assert.ThrowsAsync<ArgumentException>(() => tags.AttachAsync(first.Id, "#  ＃ "));
        var selection = new LibrarySelection();
        var works = await context.Works.GetWorksAsync();
        selection.SetFilter("all", "#  ＃ ");
        Assert.Empty(selection.Filter(works));
        selection.SetFilter("all", "# ＃史");
        Assert.Equal(2, selection.Filter(works).Count);
        var queries = new McpLibraryQueries(Database.OpenReadOnly(context.Database.DatabasePath));
        Assert.Empty(await queries.SearchWorksAsync(null, null, null, null, null, null, null, 10, 0, "#"));
        Assert.Equal(2, (await queries.SearchWorksAsync(null, null, null, null, null, null, null, 10, 0, "# ＃史")).Count);
    }

    [Fact]
    public async Task TagMeanRoundsHalfUpAndIgnoresIncompleteRatings()
    {
        await using var context = await TempDatabase.CreateAsync();
        var tags = new TagRepository(context.Database);
        foreach (var (allure, immersion) in new (int?, int)[] { (2, 4), (3, 5), (null, 5) })
        {
            var work = new MediaWork { Title = "标签均分", Kind = "book" };
            await context.Works.AddWorkAsync(work);
            await tags.AttachAsync(work.Id, "同一标签");
            await context.Experiences.AddExperienceAsync(new MediaExperience
            {
                WorkId = work.Id, CompletedOn = new DateOnly(2026, 10, 1),
                Allure = allure, Immersion = immersion, Rationality = 5, Illumination = 5
            });
        }
        var queries = new McpLibraryQueries(Database.OpenReadOnly(context.Database.DatabasePath));
        var summary = Assert.Single(await queries.ListTagsAsync("book", 10, 0));
        Assert.Equal(3, summary.WorkCount);
        Assert.Equal(3.7, summary.AverageRank);
    }

    [Fact]
    public async Task EqualNamesAreIndependentAcrossKindsAndReusableWithinOneKind()
    {
        await using var context = await TempDatabase.CreateAsync();
        var tags = new TagRepository(context.Database);
        var book = new MediaWork { Title = "书", Kind = "book" };
        var secondBook = new MediaWork { Title = "另一本书", Kind = "book" };
        var screen = new MediaWork { Title = "电影", Kind = "screen" };
        foreach (var work in new[] { book, secondBook, screen }) await context.Works.AddWorkAsync(work);

        await tags.AttachAsync(book.Id, "  #Sci-Fi  ");
        await tags.AttachAsync(book.Id, "sci-fi");
        await tags.AttachAsync(secondBook.Id, "sci-fi");
        await tags.AttachAsync(screen.Id, "Sci-Fi");
        await tags.AttachAsync(book.Id, "建筑");
        var works = await context.Works.GetWorksAsync();
        var bookTag = Assert.Single(works.Single(work => work.Id == book.Id).Tags, tag => tag.Name == "Sci-Fi");
        var screenTag = Assert.Single(works.Single(work => work.Id == screen.Id).Tags);
        Assert.NotEqual(bookTag.Id, screenTag.Id);
        Assert.Equal(bookTag, Assert.Single(works.Single(work => work.Id == secondBook.Id).Tags));
        var catalog = await tags.GetSummariesAsync();
        Assert.Equal(2, catalog.Single(summary => summary.Tag == bookTag).WorkCount);
        Assert.Equal(1, catalog.Single(summary => summary.Tag == screenTag).WorkCount);

        var selection = new LibrarySelection();
        selection.ToggleTag(bookTag);
        Assert.Equal("book", selection.Kind);
        Assert.Equal(2, selection.Filter(works).Count);
        var architecture = Assert.Single(catalog, item => item.Tag.Name == "建筑").Tag;
        selection.ToggleTag(architecture);
        Assert.Equal(book.Id, Assert.Single(selection.Filter(works)).Id);
        selection.SetFilter("book", "另一本");
        Assert.Empty(selection.Filter(works));
        selection.SetFilter("book", "#sci-fi");
        Assert.Equal(book.Id, Assert.Single(selection.Filter(works)).Id);
        selection.ToggleTag(screenTag);
        selection.SetFilter("screen", string.Empty);
        Assert.Equal(screen.Id, Assert.Single(selection.Filter(works)).Id);
        Assert.Equal(screenTag.Id, Assert.Single(selection.SelectedTagIds));

        await Assert.ThrowsAsync<InvalidOperationException>(() => tags.RenameAsync(bookTag.Id, "建筑"));
        await tags.RenameAsync(bookTag.Id, "科幻");
        Assert.Contains((await context.Works.GetWorkAsync(book.Id))!.Tags, tag => tag.Name == "科幻");
        Assert.Equal(screenTag, Assert.Single((await context.Works.GetWorkAsync(screen.Id))!.Tags));
        await tags.DetachAsync(book.Id, bookTag.Id);
        await context.Works.DeleteWorkAsync(secondBook.Id);
        Assert.Equal(0, (await tags.GetSummariesAsync()).Single(summary => summary.Tag.Id == bookTag.Id).WorkCount);
        Assert.Equal(1, (await tags.GetSummariesAsync()).Single(summary => summary.Tag.Id == screenTag.Id).WorkCount);
    }

    [Fact]
    public async Task VersionFourMigrationPreservesWorksAndEnforcesKindOnAssociations()
    {
        await using var context = await TempDatabase.CreateAsync();
        var book = new MediaWork { Title = "旧书", Kind = "book" };
        var screen = new MediaWork { Title = "旧电影", Kind = "screen" };
        await context.Works.AddWorkAsync(book);
        await context.Works.AddWorkAsync(screen);
        await using var connection = await new SqliteConnectionFactory(context.Database).OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = "DROP TABLE work_tags; DROP TABLE tags; DROP INDEX idx_works_id_kind; PRAGMA user_version = 4;";
        await command.ExecuteNonQueryAsync();
        await connection.CloseAsync();

        await context.Database.InitializeAsync();
        Assert.True(File.Exists(context.Database.MigrationBackupPath));
        var migrated = await context.Works.GetWorksAsync();
        Assert.Equal(2, migrated.Count);
        Assert.All(migrated, work => Assert.Empty(work.Tags));
        var tags = new TagRepository(context.Database);
        await tags.AttachAsync(book.Id, "章节");
        var bookTag = Assert.Single(await tags.GetSummariesAsync()).Tag;

        await connection.OpenAsync();
        command.CommandText = "PRAGMA foreign_keys = ON;";
        await command.ExecuteNonQueryAsync();
        command.CommandText = "INSERT INTO work_tags (work_id, tag_id, kind) VALUES ($work, $tag, 'screen');";
        command.Parameters.AddWithValue("$work", screen.Id);
        command.Parameters.AddWithValue("$tag", bookTag.Id);
        var exception = await Assert.ThrowsAsync<SqliteException>(() => command.ExecuteNonQueryAsync());
        Assert.Equal(787, exception.SqliteExtendedErrorCode);
    }

    [Fact]
    public async Task ChangingWorkKindMigratesTagsWithoutForeignKeyFailure()
    {
        await using var context = await TempDatabase.CreateAsync();
        var tags = new TagRepository(context.Database);
        var work = new MediaWork { Title = "跨媒介作品", Author = "作者", Kind = "book" };
        var film = new MediaWork { Title = "已有影视", Kind = "screen" };
        await context.Works.AddWorkAsync(film);
        await tags.AttachAsync(film.Id, "建筑美学");
        var existing = Assert.Single((await context.Works.GetWorkAsync(film.Id))!.Tags);
        await context.Works.AddWorkAsync(work);
        await tags.AttachAsync(work.Id, "建筑美学");
        await tags.AttachAsync(work.Id, "会重读");

        await context.Works.UpdateWorkMetadataAsync(new MediaWork
        {
            Id = work.Id,
            Title = work.Title,
            Author = work.Author,
            Kind = "screen",
            UpdatedAt = DateTimeOffset.UtcNow
        });

        var updated = await context.Works.GetWorkAsync(work.Id);
        Assert.NotNull(updated);
        Assert.Equal("screen", updated!.Kind);
        Assert.Equal(2, updated.Tags.Count);
        Assert.All(updated.Tags, tag => Assert.Equal("screen", tag.Kind));
        Assert.Contains(existing, updated.Tags);
        Assert.Contains(updated.Tags, tag => tag.Name == "会重读");

        var summaries = await tags.GetSummariesAsync();
        Assert.All(summaries.Where(item => item.Tag.Kind == "book"), item => Assert.Equal(0, item.WorkCount));
        Assert.Equal(2, summaries.Single(item => item.Tag == existing).WorkCount);
        Assert.Single(summaries, item => item.Tag.Kind == "screen" && item.WorkCount == 1);
    }

    [Fact]
    public async Task FailedKindChangeRestoresTheOriginalTagLinks()
    {
        await using var context = await TempDatabase.CreateAsync();
        var work = new MediaWork { Title = "保留标签", Kind = "book" };
        await context.Works.AddWorkAsync(work);
        await new TagRepository(context.Database).AttachAsync(work.Id, "社会学");
        var original = Assert.Single((await context.Works.GetWorkAsync(work.Id))!.Tags);

        await Assert.ThrowsAsync<SqliteException>(() => context.Works.UpdateWorkMetadataAsync(
            new MediaWork { Id = work.Id, Title = work.Title, Kind = "invalid" }));

        var restored = await context.Works.GetWorkAsync(work.Id);
        Assert.NotNull(restored);
        Assert.Equal("book", restored.Kind);
        Assert.Equal(original, Assert.Single(restored.Tags));
    }

    [Fact]
    public async Task MergeDeleteAndCleanUnusedTagsPreserveWorksAndDeduplicateLinks()
    {
        await using var context = await TempDatabase.CreateAsync();
        var tags = new TagRepository(context.Database);
        var sharedBook = new MediaWork { Title = "重叠书", Kind = "book" };
        var suibiOnlyBook = new MediaWork { Title = "随笔书", Kind = "book" };
        var film = new MediaWork { Title = "电影", Kind = "screen" };
        foreach (var work in new[] { sharedBook, suibiOnlyBook, film }) await context.Works.AddWorkAsync(work);

        await tags.AttachAsync(sharedBook.Id, "散文");
        await tags.AttachAsync(sharedBook.Id, "随笔");
        await tags.AttachAsync(suibiOnlyBook.Id, "随笔");
        await tags.AttachAsync(film.Id, "纪录片");

        var catalog = await tags.GetSummariesAsync();
        var sanwen = catalog.Single(item => item.Tag.Name == "散文").Tag;
        var suibi = catalog.Single(item => item.Tag.Name == "随笔").Tag;
        var filmTag = catalog.Single(item => item.Tag.Name == "纪录片").Tag;

        await Assert.ThrowsAsync<InvalidOperationException>(() => tags.MergeAsync(suibi.Id, suibi.Id));
        await Assert.ThrowsAsync<InvalidOperationException>(() => tags.MergeAsync(suibi.Id, filmTag.Id));

        await tags.MergeAsync(suibi.Id, sanwen.Id);
        var afterMerge = await tags.GetSummariesAsync();
        Assert.DoesNotContain(afterMerge, item => item.Tag.Id == suibi.Id);
        Assert.Equal(2, afterMerge.Single(item => item.Tag.Id == sanwen.Id).WorkCount);

        await tags.DetachAsync(film.Id, filmTag.Id);
        Assert.Equal(1, await tags.DeleteUnusedAsync());
        Assert.DoesNotContain(await tags.GetSummariesAsync(), item => item.Tag.Id == filmTag.Id);

        await tags.DeleteAsync(sanwen.Id);
        Assert.Empty(await tags.GetSummariesAsync());
        Assert.Equal(3, (await context.Works.GetWorksAsync()).Count);
    }
}
