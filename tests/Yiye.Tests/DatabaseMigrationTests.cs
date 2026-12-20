using Microsoft.Data.Sqlite;
using Yiye.Data;

namespace Yiye.Tests;

public sealed class DatabaseMigrationTests
{
    [Fact]
    public async Task CurrentInitialization_PreservesExistingJournalModeAndDatabaseBytes()
    {
        await using var context = await TempDatabase.CreateAsync();
        await context.Works.AddWorkAsync(new Yiye.Models.MediaWork { Title = "startup-test", Kind = "book" });
        await using (var connection = new SqliteConnection(context.Database.ConnectionString))
        {
            await connection.OpenAsync();
            Assert.Equal("delete", await ScalarAsync(connection, "PRAGMA journal_mode=DELETE;"));
        }
        var before = await ReadDatabaseBytesAsync();

        await new Database(context.Database.DatabasePath, pooling: false).InitializeAsync();
        Assert.Single(await context.Works.GetWorksAsync());

        Assert.Equal(before, await ReadDatabaseBytesAsync());

        async Task<byte[]> ReadDatabaseBytesAsync()
        {
            await using var file = File.Open(context.Database.DatabasePath, FileMode.Open,
                FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var bytes = new MemoryStream();
            await file.CopyToAsync(bytes);
            return bytes.ToArray();
        }
    }

    [Fact]
    public async Task CurrentMigration_PreservesLegacyInProgressState()
    {
        var root = TempDatabase.CreateTestDirectory();
        var databasePath = Path.Combine(root, "records.db");
        try
        {
            await CreateLegacyInProgressDatabaseAsync(databasePath);
            var database = new Database(databasePath, pooling: false);

            await database.InitializeAsync();

            var work = await new WorkRepository(database).GetWorkAsync("work-active");
            var active = Assert.Single(
                await new ExperienceRepository(database).GetExperiencesAsync("work-active"),
                experience => experience.StartedOn is not null && experience.CompletedOn is null);
            Assert.Equal("in_progress", work?.Status);
            Assert.Equal(new DateOnly(2026, 8, 3), active.StartedOn);
        }
        finally
        {
            await TempDatabase.DeleteDirectoryAsync(root);
        }
    }

    [Fact]
    public async Task CurrentMigration_RepairsLegacyExperienceOnceAndAddsAuthorColumn()
    {
        var root = TempDatabase.CreateTestDirectory();
        var databasePath = Path.Combine(root, "records.db");
        try
        {
            await CreateVersionOneInProgressDatabaseAsync(databasePath);
            var database = new Database(databasePath, pooling: false);

            await database.InitializeAsync();

            var active = Assert.Single(
                await new ExperienceRepository(database).GetExperiencesAsync("work-active"),
                experience => experience.StartedOn is not null && experience.CompletedOn is null);
            Assert.Equal(new DateOnly(2026, 8, 3), active.StartedOn);
            await using (var connection = new SqliteConnection(database.ConnectionString))
            {
                await connection.OpenAsync();
                Assert.Equal(6L, await ScalarInt64Async(connection, "PRAGMA user_version;"));
                Assert.Equal(1L, await ScalarInt64Async(connection, "SELECT COUNT(*) FROM pragma_table_info('works') WHERE name='author';"));
                Assert.Equal(1L, await ScalarInt64Async(connection, "SELECT COUNT(*) FROM works WHERE id='work-active' AND author IS NULL;"));
                var reset = connection.CreateCommand();
                reset.CommandText = "UPDATE experiences SET started_on=NULL WHERE id='work-active-legacy-1';";
                await reset.ExecuteNonQueryAsync();
            }

            await new Database(databasePath, pooling: false).InitializeAsync();

            Assert.DoesNotContain(
                await new ExperienceRepository(new Database(databasePath, pooling: false)).GetExperiencesAsync("work-active"),
                experience => experience.StartedOn is not null && experience.CompletedOn is null);
        }
        finally
        {
            await TempDatabase.DeleteDirectoryAsync(root);
        }
    }

    [Fact]
    public async Task CurrentMigration_ClampsAllureAndPreservesRecoveryCopy()
    {
        var root = TempDatabase.CreateTestDirectory();
        var databasePath = Path.Combine(root, "records.db");
        try
        {
            await CreateVersionZeroDatabaseAsync(databasePath);
            var database = new Database(databasePath, pooling: false);

            await database.InitializeAsync();

            Assert.True(File.Exists(database.MigrationBackupPath));
            await using (var current = new SqliteConnection(database.ConnectionString))
            {
                await current.OpenAsync();
                Assert.Equal(6L, await ScalarInt64Async(current, "PRAGMA user_version;"));
                Assert.Equal(3L, await ScalarInt64Async(current, "SELECT allure FROM experiences WHERE id='experience-1';"));
                await AssertFixtureContentPreservedAsync(current);

                var invalid = current.CreateCommand();
                invalid.CommandText = "UPDATE experiences SET allure=4 WHERE id='experience-1';";
                await Assert.ThrowsAsync<SqliteException>(() => invalid.ExecuteNonQueryAsync());
            }

            var backupConnectionString = new SqliteConnectionStringBuilder { DataSource = database.MigrationBackupPath, Pooling = false }.ToString();
            await using (var backup = new SqliteConnection(backupConnectionString))
            {
                await backup.OpenAsync();
                Assert.Equal(0L, await ScalarInt64Async(backup, "PRAGMA user_version;"));
                Assert.Equal(5L, await ScalarInt64Async(backup, "SELECT allure FROM experiences WHERE id='experience-1';"));
                await AssertFixtureContentPreservedAsync(backup);
            }

            await new WorkRepository(database).DeleteWorkAsync("work-1");

            var reopened = new Database(databasePath, pooling: false);
            await reopened.InitializeAsync();
            Assert.Null(await new WorkRepository(reopened).GetWorkAsync("work-1"));
        }
        finally
        {
            await TempDatabase.DeleteDirectoryAsync(root);
        }
    }

    [Theory]
    [InlineData("")]
    [InlineData("invalid backup")]
    public async Task CurrentMigration_ReplacesInvalidExistingRecoveryCopy(string invalid)
    {
        var root = TempDatabase.CreateTestDirectory();
        var databasePath = Path.Combine(root, "records.db");
        try
        {
            await CreateVersionZeroDatabaseAsync(databasePath);
            var database = new Database(databasePath, pooling: false);
            await File.WriteAllTextAsync(database.MigrationBackupPath, invalid);

            await database.InitializeAsync();

            var backupConnectionString = new SqliteConnectionStringBuilder
            {
                DataSource = database.MigrationBackupPath,
                Pooling = false,
                Mode = SqliteOpenMode.ReadOnly
            }.ToString();
            await using var backup = new SqliteConnection(backupConnectionString);
            await backup.OpenAsync();
            Assert.Equal("ok", Convert.ToString(await ScalarAsync(backup, "PRAGMA integrity_check;")));
            Assert.Equal(5L, await ScalarInt64Async(backup, "SELECT allure FROM experiences WHERE id='experience-1';"));
        }
        finally
        {
            await TempDatabase.DeleteDirectoryAsync(root);
        }
    }

    [Fact]
    public async Task RetryingAfterAnIntermediateCommitPreservesTheOriginalRecoveryCopy()
    {
        var root = TempDatabase.CreateTestDirectory();
        try
        {
            var db = new Database(Path.Combine(root, "records.db"), pooling: false);
            await CreateVersionZeroDatabaseAsync(db.DatabasePath);
            await using var connection = new SqliteConnection(db.ConnectionString);
            await connection.OpenAsync();
            await ScalarAsync(connection, "CREATE TABLE tags(id TEXT PRIMARY KEY);");
            await Assert.ThrowsAsync<SqliteException>(() => db.InitializeAsync());
            Assert.Equal(4, await ScalarInt64Async(connection, "PRAGMA user_version;"));
            await ScalarAsync(connection, "DROP TABLE tags;");

            await db.InitializeAsync();
            Assert.Equal(6, await ScalarInt64Async(connection, "PRAGMA user_version;"));
            Assert.Equal(3, await ScalarInt64Async(connection, "SELECT allure FROM experiences;"));
            await using var original = new SqliteConnection(Database.OpenReadOnly(db.MigrationBackupPath).ConnectionString);
            await original.OpenAsync();
            Assert.Equal(0, await ScalarInt64Async(original, "PRAGMA user_version;"));
            Assert.Equal(5, await ScalarInt64Async(original, "SELECT allure FROM experiences;"));
            await AssertFixtureContentPreservedAsync(original);
            var retryPath = Path.ChangeExtension(db.MigrationBackupPath, "from-v4.bak");
            await using var retry = new SqliteConnection(Database.OpenReadOnly(retryPath).ConnectionString);
            await retry.OpenAsync();
            Assert.Equal(4, await ScalarInt64Async(retry, "PRAGMA user_version;"));
            Assert.Equal(3, await ScalarInt64Async(retry, "SELECT allure FROM experiences;"));
        }
        finally { await TempDatabase.DeleteDirectoryAsync(root); }
    }

    private static async Task CreateVersionZeroDatabaseAsync(string path)
    {
        var connectionString = new SqliteConnectionStringBuilder { DataSource = path, Pooling = false }.ToString();
        await using var connection = new SqliteConnection(connectionString);
        await connection.OpenAsync();
        var command = connection.CreateCommand();
        command.CommandText = """
            PRAGMA foreign_keys=ON;
            CREATE TABLE media_entries (
                id TEXT PRIMARY KEY, title TEXT NOT NULL,
                kind TEXT NOT NULL CHECK (kind IN ('book', 'screen')),
                status TEXT NULL, completed_on TEXT NULL,
                rating INTEGER NULL,
                allure INTEGER NULL CHECK (allure IS NULL OR allure BETWEEN 1 AND 5),
                immersion INTEGER NULL, rationality INTEGER NULL, illumination INTEGER NULL,
                notes TEXT NULL, created_at TEXT NOT NULL, updated_at TEXT NOT NULL
            );
            CREATE TABLE works (
                id TEXT PRIMARY KEY, title TEXT NOT NULL, subtitle TEXT NULL,
                kind TEXT NOT NULL CHECK (kind IN ('book', 'screen')),
                status TEXT NULL, total_episodes INTEGER NULL,
                created_at TEXT NOT NULL, updated_at TEXT NOT NULL
            );
            CREATE TABLE experiences (
                id TEXT PRIMARY KEY,
                work_id TEXT NOT NULL REFERENCES works(id) ON DELETE CASCADE,
                started_on TEXT NULL, completed_on TEXT NULL,
                allure INTEGER NULL CHECK (allure IS NULL OR allure BETWEEN 1 AND 5),
                immersion INTEGER NULL, rationality INTEGER NULL, illumination INTEGER NULL,
                notes TEXT NULL, created_at TEXT NOT NULL, updated_at TEXT NOT NULL
            );
            CREATE TABLE progress_entries (
                id TEXT PRIMARY KEY,
                experience_id TEXT NOT NULL REFERENCES experiences(id) ON DELETE CASCADE,
                logged_on TEXT NOT NULL, metric TEXT NOT NULL, amount INTEGER NOT NULL,
                notes TEXT NULL, created_at TEXT NOT NULL, updated_at TEXT NOT NULL
            );
            CREATE TABLE work_covers (
                id TEXT PRIMARY KEY,
                work_id TEXT NOT NULL REFERENCES works(id) ON DELETE CASCADE,
                file_name TEXT NOT NULL, sort_order INTEGER NOT NULL, created_at TEXT NOT NULL,
                UNIQUE (work_id, file_name)
            );
            INSERT INTO works VALUES ('work-1', 'migration-test', 'original subtitle', 'book', 'completed', NULL, '2026-08-01T00:00:00Z', '2026-08-01T00:00:00Z');
            INSERT INTO experiences VALUES ('experience-1', 'work-1', '2026-08-01', '2026-08-02', 5, 5, 5, 5, 'experience notes', '2026-08-01T00:00:00Z', '2026-08-02T00:00:00Z');
            INSERT INTO progress_entries VALUES ('progress-1', 'experience-1', '2026-08-01', 'duration', 30, 'progress notes', '2026-08-01T00:00:00Z', '2026-08-01T00:00:00Z');
            INSERT INTO work_covers VALUES ('cover-1', 'work-1', 'original.jpg', 0, '2026-08-01T00:00:00Z');
            """;
        await command.ExecuteNonQueryAsync();
    }

    private static async Task CreateLegacyInProgressDatabaseAsync(string path)
    {
        var connectionString = new SqliteConnectionStringBuilder { DataSource = path, Pooling = false }.ToString();
        await using var connection = new SqliteConnection(connectionString);
        await connection.OpenAsync();
        var command = connection.CreateCommand();
        command.CommandText = """
            CREATE TABLE media_entries (
                id TEXT PRIMARY KEY, title TEXT NOT NULL,
                kind TEXT NOT NULL CHECK (kind IN ('book', 'screen')),
                status TEXT NULL, completed_on TEXT NULL,
                rating INTEGER NULL,
                allure INTEGER NULL CHECK (allure IS NULL OR allure BETWEEN 1 AND 5),
                immersion INTEGER NULL, rationality INTEGER NULL, illumination INTEGER NULL,
                notes TEXT NULL, created_at TEXT NOT NULL, updated_at TEXT NOT NULL
            );
            INSERT INTO media_entries VALUES (
                'work-active', 'active-test', 'book', 'in_progress', NULL, NULL,
                NULL, NULL, NULL, NULL, NULL,
                '2026-08-03T09:00:00Z', '2026-08-03T09:00:00Z'
            );
            """;
        await command.ExecuteNonQueryAsync();
    }

    private static async Task CreateVersionOneInProgressDatabaseAsync(string path)
    {
        var connectionString = new SqliteConnectionStringBuilder { DataSource = path, Pooling = false }.ToString();
        await using var connection = new SqliteConnection(connectionString);
        await connection.OpenAsync();
        var command = connection.CreateCommand();
        command.CommandText = """
            PRAGMA user_version=1;
            CREATE TABLE works (
                id TEXT PRIMARY KEY, title TEXT NOT NULL, subtitle TEXT NULL,
                kind TEXT NOT NULL CHECK (kind IN ('book', 'screen')),
                status TEXT NULL, total_episodes INTEGER NULL,
                created_at TEXT NOT NULL, updated_at TEXT NOT NULL
            );
            CREATE TABLE experiences (
                id TEXT PRIMARY KEY,
                work_id TEXT NOT NULL REFERENCES works(id) ON DELETE CASCADE,
                started_on TEXT NULL, completed_on TEXT NULL,
                allure INTEGER NULL CHECK (allure IS NULL OR allure BETWEEN 1 AND 3),
                immersion INTEGER NULL, rationality INTEGER NULL, illumination INTEGER NULL,
                notes TEXT NULL, created_at TEXT NOT NULL, updated_at TEXT NOT NULL
            );
            INSERT INTO works VALUES (
                'work-active', 'active-test', NULL, 'book', 'in_progress', NULL,
                '2026-08-03T09:00:00Z', '2026-08-03T09:00:00Z'
            );
            INSERT INTO experiences VALUES (
                'work-active-legacy-1', 'work-active', NULL, NULL,
                NULL, NULL, NULL, NULL, NULL,
                '2026-08-03T09:00:00Z', '2026-08-03T09:00:00Z'
            );
            """;
        await command.ExecuteNonQueryAsync();
    }

    private static async Task AssertFixtureContentPreservedAsync(SqliteConnection connection)
    {
        Assert.Equal("migration-test|original subtitle", await ScalarAsync(connection,
            "SELECT title || '|' || subtitle FROM works WHERE id='work-1';"));
        Assert.Equal("work-1|2026-08-01|2026-08-02|experience notes", await ScalarAsync(connection,
            "SELECT work_id || '|' || started_on || '|' || completed_on || '|' || notes FROM experiences WHERE id='experience-1';"));
        Assert.Equal("experience-1|2026-08-01|duration|30|progress notes", await ScalarAsync(connection,
            "SELECT experience_id || '|' || logged_on || '|' || metric || '|' || amount || '|' || notes FROM progress_entries WHERE id='progress-1';"));
        Assert.Equal("work-1|original.jpg|0", await ScalarAsync(connection,
            "SELECT work_id || '|' || file_name || '|' || sort_order FROM work_covers WHERE id='cover-1';"));
        var foreignKeys = connection.CreateCommand();
        foreignKeys.CommandText = "PRAGMA foreign_key_check;";
        await using var violations = await foreignKeys.ExecuteReaderAsync();
        Assert.False(await violations.ReadAsync());
    }

    private static async Task<long> ScalarInt64Async(SqliteConnection connection, string sql)
    {
        var command = connection.CreateCommand();
        command.CommandText = sql;
        return Convert.ToInt64(await command.ExecuteScalarAsync());
    }

    private static async Task<object?> ScalarAsync(SqliteConnection connection, string sql)
    {
        var command = connection.CreateCommand();
        command.CommandText = sql;
        return await command.ExecuteScalarAsync();
    }
}
