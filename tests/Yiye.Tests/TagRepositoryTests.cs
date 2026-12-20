using Microsoft.Data.Sqlite;
using Yiye.Data;
using Yiye.Models;
using Yiye.Presentation;

namespace Yiye.Tests;

public sealed class TagRepositoryTests
{
    private const string RemoveHierarchy = """
        DROP INDEX idx_tags_siblings;
        ALTER TABLE tags DROP COLUMN parent_id;
        ALTER TABLE tags DROP COLUMN sort_order;
        """;

    [Fact]
    public async Task VersionFiveLibraryGetsSealsOnceAndKeepsItsOriginalTagLinks()
    {
        await using var context = await TempDatabase.CreateAsync();
        var work = new MediaWork { Title = "旧藏", Kind = "book" };
        await context.Works.AddWorkAsync(work);
        var tags = new TagRepository(context.Database);
        var original = new WorkTag("old-id", "中国史/秦汉", "book");
        await using (var db = await new SqliteConnectionFactory(context.Database).OpenAsync())
        {
            await using var reset = db.CreateCommand();
            reset.CommandText = RemoveHierarchy + """
                ALTER TABLE tags DROP COLUMN seal;
                INSERT INTO tags(id, kind, name, normalized_name) VALUES ('old-id', 'book', '中国史/秦汉', '中国史/秦汉');
                INSERT INTO work_tags(work_id, tag_id, kind) VALUES ($work, 'old-id', 'book');
                PRAGMA user_version = 5;
                """;
            reset.Parameters.AddWithValue("$work", work.Id);
            await reset.ExecuteNonQueryAsync();
        }

        await context.Database.InitializeAsync();
        var migrated = Assert.Single((await context.Works.GetWorkAsync(work.Id))!.Tags);
        var parent = Assert.Single(await tags.GetSummariesAsync(), item => item.Tag.Name == "中国史");
        Assert.Equal(original with { Seal = TagSeal.HanGate, ParentId = parent.Tag.Id }, migrated);
        await tags.SetSealAsync(migrated.Id, TagSeal.Bamboo);
        await context.Database.InitializeAsync();
        Assert.Equal(TagSeal.Bamboo, Assert.Single((await context.Works.GetWorkAsync(work.Id))!.Tags).Seal);
        await using var backup = new SqliteConnection(Database.OpenReadOnly(context.Database.MigrationBackupPath).ConnectionString);
        await backup.OpenAsync();
        await using var check = backup.CreateCommand();
        check.CommandText = "PRAGMA user_version;";
        Assert.Equal(5L, await check.ExecuteScalarAsync());
        check.CommandText = "SELECT tag_id FROM work_tags;";
        Assert.Equal(original.Id, await check.ExecuteScalarAsync());
    }

    [Fact]
    public async Task VersionSixGroupsExistingPathsOnceAndKeepsLinksSealsAndKinds()
    {
        await using var context = await TempDatabase.CreateAsync();
        var work = new MediaWork { Title = "旧藏", Kind = "book" };
        await context.Works.AddWorkAsync(work);
        await using (var db = await new SqliteConnectionFactory(context.Database).OpenAsync())
        {
            await using var reset = db.CreateCommand();
            reset.CommandText = RemoveHierarchy + """
                INSERT INTO tags(id, kind, name, normalized_name, seal) VALUES
                    ('p', 'book', '中国史', '中国史', 4), ('a', 'book', '中国史/秦汉', '中国史/秦汉', 5),
                    ('b', 'book', '中国史 / 元明清', '中国史 / 元明清', 2), ('c', 'screen', '中国史/秦汉', '中国史/秦汉', 3),
                    ('other', 'book', '社会学', '社会学', 3), ('old', 'book', '甲/乙/丙', '甲/乙/丙', 0);
                INSERT INTO work_tags(work_id, tag_id, kind) VALUES ($work, 'a', 'book'), ($work, 'b', 'book');
                PRAGMA user_version = 6;
                """;
            reset.Parameters.AddWithValue("$work", work.Id);
            await reset.ExecuteNonQueryAsync();
        }
        var queries = new McpLibraryQueries(Database.OpenReadOnly(context.Database.DatabasePath));
        Assert.Equal(6, (await queries.ListTagsAsync(null, 20, 0)).Count);
        Assert.Equal(2, (await queries.GetWorkSummaryAsync(work.Id))!.Tags.Length);
        Assert.Equal(work.Id, Assert.Single(await queries.SearchWorksAsync(null, "book", null, null, null, null, null, 10, 0, "中国史 / 元明清")).Id);
        await context.Database.InitializeAsync();
        var tags = new TagRepository(context.Database);
        var catalog = await tags.GetSummariesAsync();
        Assert.Equal(7, catalog.Count);
        Assert.Equal(new TagSummary(new WorkTag("p", "中国史", "book", TagSeal.Moon), 1), catalog[0]);
        Assert.Equal(new WorkTag("a", "中国史/秦汉", "book", TagSeal.Bamboo, "p"), catalog[1].Tag);
        Assert.Equal("b", catalog[2].Tag.Id);
        Assert.Null(catalog.Single(item => item.Tag.Id == "old").Tag.ParentId);
        var screenRoot = catalog.Single(item => item.Tag.Kind == "screen" && item.Tag.ParentId is null).Tag;
        Assert.Equal(screenRoot.Id, catalog.Single(item => item.Tag.Id == "c").Tag.ParentId);
        Assert.Equal(["a", "b"], (await context.Works.GetWorkAsync(work.Id))!.Tags.Select(t => t.Id));
        await context.Database.InitializeAsync();
        await tags.AttachAsync(work.Id, "中国史/元明清");
        Assert.Equal(catalog, await tags.GetSummariesAsync());
        await tags.AttachAsync(work.Id, "甲/乙/丙");
        Assert.Contains((await context.Works.GetWorkAsync(work.Id))!.Tags, tag => tag.Id == "old" && tag.ParentId is null);
        await Assert.ThrowsAsync<ArgumentException>(() => tags.AttachAsync(work.Id, "甲/乙/丁"));
    }

    [Fact]
    public async Task MovingSiblingsKeepsGroupsTogetherAndNewTagsAppendAcrossReopens()
    {
        await using var context = await TempDatabase.CreateAsync();
        var tags = new TagRepository(context.Database);
        var work = new MediaWork { Title = "跨朝代", Kind = "book" };
        var other = new MediaWork { Title = "另一部", Kind = "book" };
        var film = new MediaWork { Title = "纪录片", Kind = "screen" };
        foreach (var item in new[] { work, other, film }) await context.Works.AddWorkAsync(item);
        foreach (var item in new[] { work, film })
            foreach (var name in new[] { "小说", "中国史/元明清", "社会学", "中国史/秦汉" })
                await tags.AttachAsync(item.Id, name);
        var catalog = await tags.GetSummariesAsync();
        string Id(string name) => catalog.Single(t => t.Tag.Kind == "book" && t.Tag.Name == name).Tag.Id;
        await tags.MoveAsync(Id("中国史/秦汉"), -1);
        await tags.MoveAsync(Id("中国史/秦汉"), -1);
        await tags.MoveAsync(Id("中国史"), -1);
        await tags.MoveAsync(Id("小说"), 1);
        await tags.AttachAsync(work.Id, "中国史/隋唐");
        await tags.AttachAsync(other.Id, "小说");
        await tags.AttachAsync(work.Id, "中国史/秦汉");
        var reopened = new Database(context.Database.DatabasePath, pooling: false);
        await reopened.InitializeAsync();
        var sorted = await new TagRepository(reopened).GetSummariesAsync();
        string[] order = ["中国史", "中国史/秦汉", "中国史/元明清", "中国史/隋唐", "社会学", "小说"];
        Assert.Equal(order, sorted.Where(t => t.Tag.Kind == "book").Select(t => t.Tag.Name));
        Assert.Equal(catalog.Where(t => t.Tag.Kind == "screen"), sorted.Where(t => t.Tag.Kind == "screen"));
        Assert.Equal(order[1..], (await new WorkRepository(reopened).GetWorkAsync(work.Id))!.Tags.Select(t => t.Name));
        var queries = new McpLibraryQueries(Database.OpenReadOnly(reopened.DatabasePath));
        Assert.Equal(order, (await queries.ListTagsAsync("book", 10, 0)).Select(tag => tag.Name));
        Assert.Equal(order[1..], (await queries.GetWorkSummaryAsync(work.Id))!.Tags);
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => tags.MoveAsync(Id("小说"), 0));
    }

    [Fact]
    public async Task EditingAGroupPreservesChildIdentityAndRejectsCyclesAndConflictsAtomically()
    {
        await using var context = await TempDatabase.CreateAsync();
        var tags = new TagRepository(context.Database);
        var book = new MediaWork { Title = "逐鹿", Kind = "book" };
        await context.Works.AddWorkAsync(book);
        await tags.AttachAsync(book.Id, "中国史 / 秦汉", TagSeal.HanGate);
        await tags.AttachAsync(book.Id, "历史/秦汉");
        var initial = await tags.GetSummariesAsync();
        var root = initial[0].Tag;
        var qin = initial[1].Tag;
        Assert.Equal(root.Id, qin.ParentId);
        await Assert.ThrowsAsync<InvalidOperationException>(() => tags.DeleteAsync(root.Id));
        await Assert.ThrowsAsync<InvalidOperationException>(() => tags.MergeAsync(root.Id, qin.Id));
        await Assert.ThrowsAsync<InvalidOperationException>(() => tags.RenameAsync(qin.Id, "历史/秦汉", TagSeal.Bamboo));
        await Assert.ThrowsAsync<ArgumentException>(() => tags.RenameAsync(root.Id, "历史/中国史"));
        await Assert.ThrowsAsync<ArgumentException>(() => tags.AttachAsync(book.Id, "中国史/秦汉/西汉"));
        await Assert.ThrowsAsync<ArgumentException>(() => tags.RenameAsync(root.Id, new string('史', 23)));
        await Assert.ThrowsAsync<ArgumentException>(() => tags.AttachAsync(book.Id, "中国史/"));
        Assert.Equal(initial, await tags.GetSummariesAsync());

        await tags.RenameAsync(root.Id, "中国古代史", TagSeal.Bamboo);
        var renamed = await tags.GetSummariesAsync();
        Assert.Equal(root with { Name = "中国古代史", Seal = TagSeal.Bamboo }, renamed[0].Tag);
        Assert.Equal(qin with { Name = "中国古代史/秦汉" }, renamed[1].Tag);
        await tags.RenameAsync(qin.Id, "历史/西汉");
        var moved = await tags.GetSummariesAsync();
        Assert.Equal(0, moved[0].WorkCount);
        Assert.Equal(1, moved[1].WorkCount);
        Assert.Equal(qin with { Name = "历史/西汉", ParentId = initial[2].Tag.Id }, moved[^1].Tag);
        await tags.RenameAsync(qin.Id, "西汉");
        await Assert.ThrowsAsync<InvalidOperationException>(() => tags.RenameAsync(qin.Id, "西汉/制度"));
        Assert.Equal(1, await tags.DeleteUnusedAsync());
        Assert.Equal(qin with { Name = "西汉", ParentId = null }, (await context.Works.GetWorkAsync(book.Id))!.Tags.Last());
    }

    [Fact]
    public async Task RollupCountsEachWorkOnceIncludingDirectLinksAndKeepsNonemptyParents()
    {
        await using var context = await TempDatabase.CreateAsync();
        var tags = new TagRepository(context.Database);
        var first = new MediaWork { Title = "通史", Kind = "book" };
        var second = new MediaWork { Title = "断代史", Kind = "book" };
        foreach (var work in new[] { first, second }) await context.Works.AddWorkAsync(work);
        await tags.AttachAsync(first.Id, "中国史");
        await tags.AttachAsync(first.Id, "中国史/秦汉");
        await tags.AttachAsync(first.Id, "中国史/元明清");
        await tags.AttachAsync(second.Id, "中国史/秦汉");
        var all = await tags.GetSummariesAsync();
        Assert.Equal([2, 2, 1], all.Select(item => item.WorkCount));
        var queries = new McpLibraryQueries(Database.OpenReadOnly(context.Database.DatabasePath));
        Assert.Equal([2, 2, 1], (await queries.ListTagsAsync("book", 10, 0)).Select(item => item.WorkCount));
        Assert.Equal(2, (await queries.SearchWorksAsync(null, "book", null, null, null, null, null, 10, 0, "中国史")).Count);
        Assert.Equal(first.Id, Assert.Single(await queries.SearchWorksAsync(null, "book", null, null, null, null, null, 10, 0, "中国史/元明清")).Id);
        await context.Works.DeleteWorkAsync(first.Id);
        Assert.Equal(1, await tags.DeleteUnusedAsync());
        Assert.Equal([1, 1], (await tags.GetSummariesAsync()).Select(item => item.WorkCount));
        await context.Works.DeleteWorkAsync(second.Id);
        Assert.Equal(2, await tags.DeleteUnusedAsync());
        Assert.Empty(await tags.GetSummariesAsync());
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
    public async Task ChangingKindReusesOnlyTheDestinationGroupAndItsSeals()
    {
        await using var context = await TempDatabase.CreateAsync();
        var tags = new TagRepository(context.Database);
        var book = new MediaWork { Title = "改编作品", Kind = "book" };
        var film = new MediaWork { Title = "电影", Kind = "screen" };
        await context.Works.AddWorkAsync(book);
        await context.Works.AddWorkAsync(film);
        await tags.AttachAsync(book.Id, "中国史/秦汉", TagSeal.Bamboo);
        await tags.AttachAsync(book.Id, "中国史/元明清");
        await tags.AttachAsync(film.Id, "中国史/秦汉", TagSeal.People);
        var destination = Assert.Single((await context.Works.GetWorkAsync(film.Id))!.Tags);
        await context.Works.UpdateWorkMetadataAsync(new MediaWork { Id = book.Id, Title = book.Title, Kind = "screen" });
        var moved = (await context.Works.GetWorkAsync(book.Id))!.Tags;
        Assert.Equal(destination, moved[0]);
        Assert.Equal("元明清", moved[1].Label);
        Assert.Equal(destination.ParentId, moved[1].ParentId);
        var catalog = await tags.GetSummariesAsync();
        Assert.Equal(2, catalog.Single(tag => tag.Tag.Id == destination.ParentId).WorkCount);
        Assert.All(catalog.Where(tag => tag.Tag.Kind == "book"), item => Assert.Equal(0, item.WorkCount));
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
