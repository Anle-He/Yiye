using Microsoft.Data.Sqlite;
using Yiye.Data;
using Yiye.Models;

namespace Yiye.Tests;

public sealed class ThoughtsRepositoryTests
{
    [Fact]
    public async Task SearchMatchesEarlierContentAndLocationsWithoutReplacingLatestPreview()
    {
        await using var context = await TempDatabase.CreateAsync();
        var work = await AddWorkAsync(context, "随记检索");
        var repository = new ThoughtsRepository(context.Database);
        await repository.AddNoteAsync(new ThoughtNote
        {
            WorkId = work.Id, LoggedOn = new(2026, 1, 1), Content = "琥珀和松香", Location = "Page 19"
        });
        await repository.AddNoteAsync(new ThoughtNote
        {
            WorkId = work.Id, LoggedOn = new(2026, 1, 2), Content = "另一个主题"
        });
        var works = await context.Works.GetWorksAsync();
        foreach (var query in new[] { " 琥珀 ", "page 19", "主题", "随记检索", "" })
        {
            var summary = Assert.Single(await repository.GetSummariesAsync(works, query));
            Assert.Equal(2, summary.NoteCount);
            Assert.Equal("另一个主题", summary.LatestNote);
        }
        Assert.Empty(await repository.GetSummariesAsync(works, "无匹配"));
    }

    [Fact]
    public async Task Origin_CanBeReplacedOrClearedAndPreservesLines()
    {
        await using var context = await TempDatabase.CreateAsync();
        var work = await AddWorkAsync(context, "缘起");
        var repository = new ThoughtsRepository(context.Database);
        const string origin = "朋友提起这本书。\r\n想看看它如何写日常。";

        var empty = Assert.IsType<WorkThoughts>(await repository.GetWorkThoughtsAsync(work.Id));
        Assert.Null(empty.Origin);
        Assert.Empty(empty.Notes);
        Assert.Null(await repository.GetWorkThoughtsAsync("missing"));

        await repository.SaveOriginAsync(work.Id, origin);
        Assert.Equal(origin, (await repository.GetWorkThoughtsAsync(work.Id))!.Origin);
        var firstSummary = Assert.Single(await repository.GetSummariesAsync());
        Assert.Equal(origin, firstSummary.Origin);
        Assert.Null(firstSummary.LatestNote);
        Assert.Equal(0, firstSummary.NoteCount);

        await repository.SaveOriginAsync(work.Id, "换一个角度读。\n无需承诺读完。");
        Assert.Equal("换一个角度读。\n无需承诺读完。", Assert.Single(await repository.GetSummariesAsync()).Origin);

        await repository.SaveOriginAsync(work.Id, " \r\n\t");
        Assert.Null((await repository.GetWorkThoughtsAsync(work.Id))!.Origin);
        Assert.Empty(await repository.GetSummariesAsync());
        await repository.SaveOriginAsync(work.Id, null);
        Assert.Empty(await repository.GetSummariesAsync());
    }

    [Fact]
    public async Task Notes_CreateEditReopenAndDeletePreserveContentAndCreationTime()
    {
        await using var context = await TempDatabase.CreateAsync();
        var work = await AddWorkAsync(context, "读中随记");
        var repository = new ThoughtsRepository(context.Database);
        var created = new DateTimeOffset(2026, 11, 1, 10, 30, 0, TimeSpan.FromHours(8));
        var note = new ThoughtNote
        {
            WorkId = work.Id,
            Content = "一句突然想到的话。\r\n  这一行保留缩进。\n",
            Location = "第 3 章，p. 27",
            LoggedOn = new DateOnly(2026, 11, 1),
            CreatedAt = created,
            UpdatedAt = created
        };
        await repository.AddNoteAsync(note);
        Assert.Equal(note.Content, Assert.Single((await repository.GetWorkThoughtsAsync(work.Id))!.Notes).Content);

        var edited = new ThoughtNote
        {
            Id = note.Id,
            WorkId = work.Id,
            Content = "补了一点想法。\n下一次可以从这里接着想。",
            Location = null,
            LoggedOn = new DateOnly(2026, 11, 2),
            CreatedAt = created.AddYears(1),
            UpdatedAt = created.AddDays(1)
        };
        await repository.UpdateNoteAsync(edited);

        var reopenedDatabase = new Database(context.Database.DatabasePath, pooling: false);
        await reopenedDatabase.InitializeAsync();
        var reopened = new ThoughtsRepository(reopenedDatabase);
        var persisted = Assert.Single((await reopened.GetWorkThoughtsAsync(work.Id))!.Notes);
        Assert.Equal(note.Id, persisted.Id);
        Assert.Equal(edited.Content, persisted.Content);
        Assert.Null(persisted.Location);
        Assert.Equal(edited.LoggedOn, persisted.LoggedOn);
        Assert.Equal(created, persisted.CreatedAt);
        Assert.Equal(edited.UpdatedAt, persisted.UpdatedAt);

        await reopened.DeleteNoteAsync(note.Id, work.Id);
        Assert.Empty((await reopened.GetWorkThoughtsAsync(work.Id))!.Notes);
        Assert.Empty(await reopened.GetSummariesAsync());
    }

    [Fact]
    public async Task BlankNotes_AreRejectedOnCreateAndUpdate()
    {
        const string content = "\u3000 \t\r\n";
        await using var context = await TempDatabase.CreateAsync();
        var work = await AddWorkAsync(context, "空白校验");
        var repository = new ThoughtsRepository(context.Database);
        var note = new ThoughtNote { WorkId = work.Id, Content = "原来的随记" };
        await repository.AddNoteAsync(note);

        await Assert.ThrowsAsync<ArgumentException>(() => repository.AddNoteAsync(new ThoughtNote { WorkId = work.Id, Content = content }));
        await Assert.ThrowsAsync<ArgumentException>(() => repository.UpdateNoteAsync(new ThoughtNote { Id = note.Id, WorkId = work.Id, Content = content }));

        Assert.Equal(note.Content, Assert.Single((await repository.GetWorkThoughtsAsync(work.Id))!.Notes).Content);
    }

    [Fact]
    public async Task Summaries_IncludeOnlyThoughtsAndSortByLastChangeWhileNotesKeepReadingOrder()
    {
        await using var context = await TempDatabase.CreateAsync();
        var recent = await AddWorkAsync(context, "有两条随记");
        var originOnly = await AddWorkAsync(context, "只有缘起");
        var earlier = await AddWorkAsync(context, "较早随记");
        await AddWorkAsync(context, "没有思绪");
        var repository = new ThoughtsRepository(context.Database);
        await repository.SaveOriginAsync(originOnly.Id, "想从这里开始。");
        var referenceTime = Assert.Single(await repository.GetSummariesAsync()).UpdatedAt;

        await repository.AddNoteAsync(new ThoughtNote
        {
            WorkId = recent.Id, Content = "较晚读到的一句", LoggedOn = new DateOnly(2026, 11, 2),
            CreatedAt = referenceTime.AddMinutes(1), UpdatedAt = referenceTime.AddMinutes(1)
        });
        await repository.AddNoteAsync(new ThoughtNote
        {
            WorkId = earlier.Id, Content = "较早留下的一句", LoggedOn = new DateOnly(2026, 11, 3),
            CreatedAt = referenceTime.AddMinutes(-1).ToOffset(TimeSpan.FromHours(8)),
            UpdatedAt = referenceTime.AddMinutes(-1).ToOffset(TimeSpan.FromHours(8))
        });
        await repository.AddNoteAsync(new ThoughtNote
        {
            WorkId = recent.Id, Content = "后来补写的前一天想法", LoggedOn = new DateOnly(2026, 11, 1),
            CreatedAt = referenceTime.AddMinutes(2).ToOffset(TimeSpan.FromHours(-5)),
            UpdatedAt = referenceTime.AddMinutes(2).ToOffset(TimeSpan.FromHours(-5))
        });

        var summaries = await repository.GetSummariesAsync();
        Assert.Equal(new[] { recent.Id, originOnly.Id, earlier.Id }, summaries.Select(summary => summary.Work.Id));
        Assert.Equal(2, summaries[0].NoteCount);
        Assert.Equal("较晚读到的一句", summaries[0].LatestNote);
        Assert.Equal(referenceTime.AddMinutes(2), summaries[0].UpdatedAt);
        Assert.Equal(new[] { "后来补写的前一天想法", "较晚读到的一句" },
            (await repository.GetWorkThoughtsAsync(recent.Id))!.Notes.Select(note => note.Content));
    }

    [Fact]
    public async Task Thoughts_DoNotChangeWorkStateScoresOrExistingExperiences()
    {
        await using var context = await TempDatabase.CreateAsync();
        var work = await AddWorkAsync(context, "原有状态");
        var experience = new MediaExperience
        {
            WorkId = work.Id, StartedOn = new DateOnly(2026, 10, 1), CompletedOn = new DateOnly(2026, 10, 2),
            Allure = 3, Immersion = 4, Rationality = 4, Illumination = 5, Notes = "原有感想"
        };
        await context.Experiences.AddExperienceAsync(experience);
        await context.SeedHistoricalProgressAsync(experience.Id, new DateOnly(2026, 10, 1));
        var before = await SnapshotLegacyDataAsync(context.Database);
        var repository = new ThoughtsRepository(context.Database);
        var note = new ThoughtNote { WorkId = work.Id, Content = "只写一句，不填分钟或完成日期。" };
        await repository.SaveOriginAsync(work.Id, "读前想到的问题");
        await repository.AddNoteAsync(note);
        await repository.UpdateNoteAsync(new ThoughtNote { Id = note.Id, WorkId = work.Id, Content = "后来的一句" });

        Assert.Equal("completed", (await repository.GetWorkThoughtsAsync(work.Id))!.Work.Status);
        Assert.Equal(before, await SnapshotLegacyDataAsync(context.Database));

        await repository.DeleteNoteAsync(note.Id, work.Id);
        await repository.SaveOriginAsync(work.Id, null);
        Assert.Equal(before, await SnapshotLegacyDataAsync(context.Database));
    }

    [Fact]
    public async Task CrossWorkUpdateAndDelete_DoNotChangeTheOriginalNote()
    {
        await using var context = await TempDatabase.CreateAsync();
        var owner = await AddWorkAsync(context, "原作");
        var other = await AddWorkAsync(context, "另一部作品");
        var repository = new ThoughtsRepository(context.Database);
        var note = new ThoughtNote { WorkId = owner.Id, Content = "原作的想法" };
        await repository.AddNoteAsync(note);

        await Assert.ThrowsAsync<InvalidOperationException>(() => repository.UpdateNoteAsync(new ThoughtNote
        {
            Id = note.Id, WorkId = other.Id, Content = "错误归属的修改"
        }));
        await repository.DeleteNoteAsync(note.Id, other.Id);

        Assert.Equal(note.Content, Assert.Single((await repository.GetWorkThoughtsAsync(owner.Id))!.Notes).Content);
        Assert.Empty((await repository.GetWorkThoughtsAsync(other.Id))!.Notes);
        Assert.Equal(owner.Id, Assert.Single(await repository.GetSummariesAsync()).Work.Id);
    }

    [Fact]
    public async Task DeletingWork_CascadesThoughtsAndLeavesOtherWorksIntact()
    {
        await using var context = await TempDatabase.CreateAsync();
        var removed = await AddWorkAsync(context, "将删除");
        var retained = await AddWorkAsync(context, "保留");
        var repository = new ThoughtsRepository(context.Database);
        foreach (var work in new[] { removed, retained })
        {
            await repository.SaveOriginAsync(work.Id, "缘起");
            await repository.AddNoteAsync(new ThoughtNote { WorkId = work.Id, Content = "随记" });
        }

        await context.Works.DeleteWorkAsync(removed.Id);

        Assert.Null(await repository.GetWorkThoughtsAsync(removed.Id));
        Assert.Single((await repository.GetWorkThoughtsAsync(retained.Id))!.Notes);
        Assert.Equal(retained.Id, Assert.Single(await repository.GetSummariesAsync()).Work.Id);
        await using var connection = await new SqliteConnectionFactory(context.Database).OpenAsync();
        Assert.Equal(1L, await ScalarAsync(connection, "SELECT COUNT(*) FROM work_thoughts;"));
        Assert.Equal(1L, await ScalarAsync(connection, "SELECT COUNT(*) FROM thought_notes;"));
        Assert.Equal(0L, await ScalarAsync(connection, "SELECT COUNT(*) FROM pragma_foreign_key_check;"));
    }

    [Fact]
    public async Task FailedSummaryWrite_RollsBackNoteInsert()
    {
        await using var context = await TempDatabase.CreateAsync();
        var work = await AddWorkAsync(context, "事务");
        await ExecuteAsync(context.Database, "CREATE TRIGGER reject_thoughts BEFORE INSERT ON work_thoughts BEGIN SELECT RAISE(ABORT, 'test failure'); END;");
        var repository = new ThoughtsRepository(context.Database);

        await Assert.ThrowsAsync<SqliteException>(() => repository.AddNoteAsync(new ThoughtNote { WorkId = work.Id, Content = "不能只存一半" }));

        Assert.Empty((await repository.GetWorkThoughtsAsync(work.Id))!.Notes);
        Assert.Empty(await repository.GetSummariesAsync());
    }

    [Fact]
    public async Task VersionThreeMigration_CreatesRecoveryCopyPreservesAllOldRowsAndIsRepeatable()
    {
        await using var context = await TempDatabase.CreateAsync();
        var work = await AddWorkAsync(context, "迁移前作品");
        await context.Experiences.AddExperienceAsync(new MediaExperience
        {
            Id = "existing-experience", WorkId = work.Id,
            StartedOn = new DateOnly(2026, 10, 1), CompletedOn = new DateOnly(2026, 10, 2),
            Allure = 3, Immersion = 4, Rationality = 5, Illumination = 4, Notes = "原有感想\n第二行"
        });
        await context.SeedHistoricalProgressAsync("existing-experience", new DateOnly(2026, 10, 1));
        await using (var connection = await new SqliteConnectionFactory(context.Database).OpenAsync())
        {
            var seed = connection.CreateCommand();
            seed.CommandText = """
                INSERT INTO work_covers (id, work_id, file_name, sort_order, created_at)
                VALUES ('existing-cover', $workId, 'existing.jpg', 0, '2026-10-01T00:00:00Z');
                INSERT INTO media_entries (id, title, kind, status, completed_on, rating, allure, immersion, rationality, illumination, notes, created_at, updated_at)
                VALUES ('legacy-work', '旧版本记录', 'book', 'completed', '2026-09-01', 5, 3, 4, 5, 4, '旧笔记', '2026-09-01T00:00:00Z', '2026-09-01T00:00:00Z');
                DROP TABLE thought_notes;
                DROP TABLE work_thoughts;
                DROP TABLE work_tags;
                DROP TABLE tags;
                DROP INDEX idx_works_id_kind;
                PRAGMA user_version = 3;
                """;
            seed.Parameters.AddWithValue("$workId", work.Id);
            await seed.ExecuteNonQueryAsync();
        }
        var before = await SnapshotLegacyDataAsync(context.Database);

        await context.Database.InitializeAsync();

        Assert.True(File.Exists(context.Database.MigrationBackupPath));
        Assert.EndsWith(".pre-v7.bak", context.Database.MigrationBackupPath);
        Assert.Equal(before, await SnapshotLegacyDataAsync(context.Database));
        await using (var current = await new SqliteConnectionFactory(context.Database).OpenAsync())
        {
            Assert.Equal(7L, await ScalarAsync(current, "PRAGMA user_version;"));
            Assert.Equal(0L, await ScalarAsync(current, "SELECT COUNT(*) FROM thought_notes;"));
            Assert.Equal(0L, await ScalarAsync(current, "SELECT COUNT(*) FROM work_thoughts;"));
            Assert.Equal(0L, await ScalarAsync(current, "SELECT COUNT(*) FROM pragma_foreign_key_check;"));
        }
        var backupDatabase = new Database(context.Database.MigrationBackupPath, pooling: false);
        Assert.Equal(before, await SnapshotLegacyDataAsync(backupDatabase));
        await using (var backup = await new SqliteConnectionFactory(backupDatabase).OpenAsync())
        {
            Assert.Equal(3L, await ScalarAsync(backup, "PRAGMA user_version;"));
            Assert.Equal(0L, await ScalarAsync(backup, "SELECT COUNT(*) FROM sqlite_master WHERE name IN ('thought_notes', 'work_thoughts');"));
        }
        async Task<byte[]> ReadBackupAsync()
        {
            await using var file = new FileStream(context.Database.MigrationBackupPath, FileMode.Open,
                FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var bytes = new MemoryStream();
            await file.CopyToAsync(bytes);
            return bytes.ToArray();
        }

        var backupBytes = await ReadBackupAsync();
        var repository = new ThoughtsRepository(context.Database);
        await repository.AddNoteAsync(new ThoughtNote { WorkId = work.Id, Content = "升级后留下的想法" });

        await new Database(context.Database.DatabasePath, pooling: false).InitializeAsync();

        Assert.Equal(backupBytes, await ReadBackupAsync());
        Assert.Equal(before, await SnapshotLegacyDataAsync(context.Database));
        Assert.Equal("升级后留下的想法", Assert.Single((await repository.GetWorkThoughtsAsync(work.Id))!.Notes).Content);
    }

    [Fact]
    public async Task FailedVersionFourMigration_RollsBackTablesAndVersion()
    {
        await using var context = await TempDatabase.CreateAsync();
        await AddWorkAsync(context, "失败时仍保留");
        await ExecuteAsync(context.Database, """
            DROP TABLE thought_notes;
            DROP TABLE work_thoughts;
            DROP TABLE work_tags;
            DROP TABLE tags;
            DROP INDEX idx_works_id_kind;
            CREATE TABLE thought_notes (id TEXT PRIMARY KEY);
            PRAGMA user_version = 3;
            """);
        var before = await SnapshotLegacyDataAsync(context.Database);

        await Assert.ThrowsAsync<SqliteException>(() => context.Database.InitializeAsync());

        Assert.Equal(before, await SnapshotLegacyDataAsync(context.Database));
        await using (var connection = await new SqliteConnectionFactory(context.Database).OpenAsync())
        {
            Assert.Equal(3L, await ScalarAsync(connection, "PRAGMA user_version;"));
            Assert.Equal(0L, await ScalarAsync(connection, "SELECT COUNT(*) FROM sqlite_master WHERE name = 'work_thoughts';"));
        }
        Assert.True(File.Exists(context.Database.MigrationBackupPath));
        await ExecuteAsync(context.Database, "DROP TABLE thought_notes;");
        await context.Database.InitializeAsync();
        Assert.Equal(before, await SnapshotLegacyDataAsync(context.Database));
    }

    private static async Task<MediaWork> AddWorkAsync(TempDatabase context, string title)
    {
        var work = new MediaWork { Title = title, Kind = "book", Author = "测试作者" };
        await context.Works.AddWorkAsync(work);
        return work;
    }

    private static async Task ExecuteAsync(Database database, string sql)
    {
        await using var connection = await new SqliteConnectionFactory(database).OpenAsync();
        var command = connection.CreateCommand();
        command.CommandText = sql;
        await command.ExecuteNonQueryAsync();
    }

    private static async Task<object?> ScalarAsync(SqliteConnection connection, string sql)
    {
        var command = connection.CreateCommand();
        command.CommandText = sql;
        return await command.ExecuteScalarAsync();
    }

    private static async Task<string> SnapshotLegacyDataAsync(Database database)
    {
        var tables = new Dictionary<string, List<object?[]>>();
        await using var connection = await new SqliteConnectionFactory(database).OpenAsync();
        foreach (var table in new[] { "works", "experiences", "progress_entries", "work_covers", "media_entries" })
        {
            var command = connection.CreateCommand();
            command.CommandText = $"SELECT * FROM {table} ORDER BY id;";
            var rows = new List<object?[]>();
            await using var reader = await command.ExecuteReaderAsync();
            while (await reader.ReadAsync())
            {
                var row = new object?[reader.FieldCount];
                for (var column = 0; column < reader.FieldCount; column++)
                    row[column] = reader.IsDBNull(column) ? null : reader.GetValue(column);
                rows.Add(row);
            }
            tables.Add(table, rows);
        }
        return System.Text.Json.JsonSerializer.Serialize(tables);
    }
}
