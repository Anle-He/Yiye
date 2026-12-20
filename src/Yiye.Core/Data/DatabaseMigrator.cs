using System.Globalization;
using System.IO;
using Microsoft.Data.Sqlite;
using Yiye.Models;
namespace Yiye.Data;

internal sealed class DatabaseMigrator(Database database)
{
    internal const int CurrentSchemaVersion = 7;
    private string DataDirectory => database.DataDirectory;
    private string MigrationBackupPath => database.MigrationBackupPath;
    public async Task InitializeAsync()
    {
        Directory.CreateDirectory(DataDirectory);
        Directory.CreateDirectory(database.CoversDirectory);
        await using var connection = new SqliteConnection(database.ConnectionString);
        await connection.OpenAsync();

        var schemaVersion = await GetSchemaVersionAsync(connection);
        if (schemaVersion > CurrentSchemaVersion)
        {
            throw new InvalidOperationException($"Database schema version {schemaVersion} is newer than this application supports.");
        }
        if (schemaVersion < CurrentSchemaVersion)
        {
            DatabaseBackup.Create(connection, MigrationBackupPath, schemaVersion);
            var journal = connection.CreateCommand();
            journal.CommandText = "PRAGMA journal_mode = WAL;";
            await journal.ExecuteNonQueryAsync();
        }

        var command = connection.CreateCommand();
        command.CommandText = """
            PRAGMA foreign_keys = ON;

            -- 旧表保留用于无损迁移和回退，不再作为新版界面的数据源。
            CREATE TABLE IF NOT EXISTS media_entries (
                id TEXT PRIMARY KEY,
                title TEXT NOT NULL,
                kind TEXT NOT NULL CHECK (kind IN ('book', 'screen')),
                status TEXT NULL CHECK (status IS NULL OR status IN ('planned', 'in_progress', 'completed')),
                completed_on TEXT NULL,
                rating INTEGER NULL CHECK (rating IS NULL OR rating BETWEEN 1 AND 5),
                allure INTEGER NULL CHECK (allure IS NULL OR allure BETWEEN 1 AND 3),
                immersion INTEGER NULL CHECK (immersion IS NULL OR immersion BETWEEN 1 AND 5),
                rationality INTEGER NULL CHECK (rationality IS NULL OR rationality BETWEEN 1 AND 5),
                illumination INTEGER NULL CHECK (illumination IS NULL OR illumination BETWEEN 1 AND 5),
                notes TEXT NULL,
                created_at TEXT NOT NULL,
                updated_at TEXT NOT NULL
            );

            CREATE TABLE IF NOT EXISTS works (
                id TEXT PRIMARY KEY,
                title TEXT NOT NULL,
                subtitle TEXT NULL,
                author TEXT NULL,
                kind TEXT NOT NULL CHECK (kind IN ('book', 'screen')),
                status TEXT NULL CHECK (status IS NULL OR status IN ('planned', 'in_progress', 'completed')),
                total_episodes INTEGER NULL CHECK (total_episodes IS NULL OR total_episodes > 0),
                created_at TEXT NOT NULL,
                updated_at TEXT NOT NULL
            );

            CREATE TABLE IF NOT EXISTS experiences (
                id TEXT PRIMARY KEY,
                work_id TEXT NOT NULL REFERENCES works(id) ON DELETE CASCADE,
                started_on TEXT NULL,
                completed_on TEXT NULL,
                allure INTEGER NULL CHECK (allure IS NULL OR allure BETWEEN 1 AND 3),
                immersion INTEGER NULL CHECK (immersion IS NULL OR immersion BETWEEN 1 AND 5),
                rationality INTEGER NULL CHECK (rationality IS NULL OR rationality BETWEEN 1 AND 5),
                illumination INTEGER NULL CHECK (illumination IS NULL OR illumination BETWEEN 1 AND 5),
                notes TEXT NULL,
                created_at TEXT NOT NULL,
                updated_at TEXT NOT NULL
            );

            CREATE TABLE IF NOT EXISTS progress_entries (
                id TEXT PRIMARY KEY,
                experience_id TEXT NOT NULL REFERENCES experiences(id) ON DELETE CASCADE,
                logged_on TEXT NOT NULL,
                metric TEXT NOT NULL CHECK (metric IN ('duration', 'episodes')),
                amount INTEGER NOT NULL CHECK (amount > 0),
                notes TEXT NULL,
                created_at TEXT NOT NULL,
                updated_at TEXT NOT NULL
            );

            CREATE TABLE IF NOT EXISTS work_covers (
                id TEXT PRIMARY KEY,
                work_id TEXT NOT NULL REFERENCES works(id) ON DELETE CASCADE,
                file_name TEXT NOT NULL,
                sort_order INTEGER NOT NULL CHECK (sort_order >= 0),
                created_at TEXT NOT NULL,
                UNIQUE (work_id, file_name)
            );

            CREATE INDEX IF NOT EXISTS ix_works_title ON works (title COLLATE NOCASE);
            CREATE INDEX IF NOT EXISTS ix_experiences_work_date ON experiences (work_id, completed_on DESC, created_at DESC);
            CREATE INDEX IF NOT EXISTS ix_progress_experience_date ON progress_entries (experience_id, logged_on DESC, created_at DESC);
            CREATE INDEX IF NOT EXISTS ix_work_covers_order ON work_covers (work_id, sort_order, created_at);
            """;
        await command.ExecuteNonQueryAsync();

        var legacyColumns = await GetColumnNamesAsync(connection, "media_entries");
        var experienceColumns = await GetColumnNamesAsync(connection, "experiences");
        var workColumns = await GetColumnNamesAsync(connection, "works");
        await EnsureLegacyColumnAsync(connection, legacyColumns, "allure");
        await EnsureLegacyColumnAsync(connection, legacyColumns, "immersion");
        await EnsureLegacyColumnAsync(connection, legacyColumns, "rationality");
        await EnsureLegacyColumnAsync(connection, legacyColumns, "illumination");
        await EnsureExperienceColumnAsync(connection, experienceColumns, "started_on");
        await EnsureWorkColumnAsync(connection, workColumns, "subtitle");
        await EnsureWorkColumnAsync(connection, workColumns, "total_episodes");

        var activeIndex = connection.CreateCommand();
        activeIndex.CommandText = "CREATE UNIQUE INDEX IF NOT EXISTS ux_experiences_one_active ON experiences (work_id) WHERE started_on IS NOT NULL AND completed_on IS NULL;";
        await activeIndex.ExecuteNonQueryAsync();

        if (schemaVersion < 1)
        {
            var migrate = connection.CreateCommand();
            migrate.CommandText = """
                INSERT OR IGNORE INTO works (id, title, kind, status, created_at, updated_at)
                SELECT id, title, kind, status, created_at, updated_at FROM media_entries;

                INSERT OR IGNORE INTO experiences
                    (id, work_id, started_on, completed_on, allure, immersion, rationality, illumination, notes, created_at, updated_at)
                SELECT id || '-legacy-1', id,
                       CASE WHEN status = 'in_progress' THEN substr(created_at, 1, 10) ELSE NULL END,
                       completed_on,
                       CASE WHEN allure > 3 THEN 3 ELSE allure END,
                       immersion, rationality, illumination, notes, created_at, updated_at
                FROM media_entries;
                """;
            await migrate.ExecuteNonQueryAsync();
            await MigrateToVersion1Async(connection);
        }

        if (schemaVersion < 2)
        {
            await MigrateToVersion2Async(connection);
        }
        if (schemaVersion < 3)
        {
            await MigrateToVersion3Async(connection, workColumns);
        }
        if (schemaVersion < 4)
        {
            await MigrateToVersion4Async(connection);
        }
        if (schemaVersion < 5)
        {
            await MigrateToVersion5Async(connection);
        }
        if (schemaVersion < 7)
        {
            connection.CreateFunction<string, string, int>("initial_tag_seal",
                static (name, kind) => (int)WorkTag.InitialSeal(name, kind), isDeterministic: true);
            if (schemaVersion < 6) await MigrateToVersion6Async(connection);
            await MigrateToVersion7Async(connection);
        }
    }

    private static async Task MigrateToVersion7Async(SqliteConnection connection)
    {
        connection.CreateFunction<string, string?>("tag_parent", WorkTag.ParentName, isDeterministic: true);
        connection.CreateFunction<string, string>("tag_path", WorkTag.NormalizeName, isDeterministic: true);
        var comparer = StringComparer.Create(CultureInfo.GetCultureInfo("zh-CN"), ignoreCase: true);
        connection.CreateCollation("tag_initial_order", comparer.Compare);
        await using var transaction = connection.BeginTransaction();
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            ALTER TABLE tags ADD COLUMN parent_id TEXT REFERENCES tags(id) CHECK (parent_id <> id);
            ALTER TABLE tags ADD COLUMN sort_order INTEGER NOT NULL DEFAULT 0 CHECK (sort_order >= 0);
            CREATE INDEX idx_tags_siblings ON tags(kind, parent_id, sort_order);

            -- Keep original display names and both identities if two legacy spellings collide.
            UPDATE OR IGNORE tags SET normalized_name = tag_path(normalized_name)
            WHERE tag_parent(name) IS NOT NULL AND normalized_name <> tag_path(normalized_name);

            INSERT INTO tags (id, kind, name, normalized_name, seal)
            SELECT lower(hex(randomblob(16))), kind, parent, key, initial_tag_seal(parent, kind)
            FROM (SELECT kind, MIN(tag_parent(name)) AS parent, tag_parent(normalized_name) AS key
                  FROM tags WHERE tag_parent(name) IS NOT NULL GROUP BY kind, tag_parent(normalized_name))
            WHERE true ON CONFLICT (kind, normalized_name) DO NOTHING;

            UPDATE tags AS child SET parent_id = (
                SELECT p.id FROM tags p
                WHERE p.kind = child.kind AND p.normalized_name = tag_parent(child.normalized_name)
            ) WHERE tag_parent(child.name) IS NOT NULL;

            WITH positions AS (
                SELECT t.id, ROW_NUMBER() OVER (
                    PARTITION BY t.kind, t.parent_id
                    ORDER BY EXISTS(SELECT 1 FROM tags c WHERE c.kind = t.kind AND c.parent_id = t.id) DESC,
                             t.normalized_name COLLATE tag_initial_order, t.id
                ) AS position FROM tags t
            )
            UPDATE tags SET sort_order = positions.position FROM positions WHERE tags.id = positions.id;
            PRAGMA user_version = 7;
            """;
        await command.ExecuteNonQueryAsync();
        await transaction.CommitAsync();
    }

    private static async Task MigrateToVersion6Async(SqliteConnection connection)
    {
        await using var transaction = connection.BeginTransaction();
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            ALTER TABLE tags ADD COLUMN seal INTEGER NOT NULL DEFAULT 0 CHECK (seal IN (0, 1, 2, 3, 4, 5));
            UPDATE tags SET seal = initial_tag_seal(name, kind);
            PRAGMA user_version = 6;
            """;
        await command.ExecuteNonQueryAsync();
        await transaction.CommitAsync();
    }

    private static async Task MigrateToVersion5Async(SqliteConnection connection)
    {
        await using var transaction = connection.BeginTransaction();
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            CREATE UNIQUE INDEX idx_works_id_kind ON works(id, kind);
            CREATE TABLE tags (
                id TEXT PRIMARY KEY NOT NULL,
                kind TEXT NOT NULL CHECK (kind IN ('book', 'screen')),
                name TEXT NOT NULL,
                normalized_name TEXT NOT NULL,
                UNIQUE (kind, normalized_name),
                UNIQUE (id, kind)
            );
            CREATE TABLE work_tags (
                work_id TEXT NOT NULL,
                tag_id TEXT NOT NULL,
                kind TEXT NOT NULL,
                PRIMARY KEY (work_id, tag_id),
                FOREIGN KEY (work_id, kind) REFERENCES works(id, kind) ON DELETE CASCADE,
                FOREIGN KEY (tag_id, kind) REFERENCES tags(id, kind) ON DELETE CASCADE
            );
            CREATE INDEX idx_work_tags_tag_id ON work_tags(tag_id);
            PRAGMA user_version = 5;
            """;
        await command.ExecuteNonQueryAsync();
        await transaction.CommitAsync();
    }

    private static async Task<HashSet<string>> GetColumnNamesAsync(SqliteConnection connection, string tableName)
    {
        var pragma = tableName switch
        {
            "media_entries" => "PRAGMA table_info(media_entries);",
            "experiences" => "PRAGMA table_info(experiences);",
            "works" => "PRAGMA table_info(works);",
            _ => throw new InvalidOperationException("Unsupported database table inspection.")
        };
        var columns = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var info = connection.CreateCommand();
        info.CommandText = pragma;
        await using var reader = await info.ExecuteReaderAsync();
        while (await reader.ReadAsync())
        {
            columns.Add(reader.GetString(1));
        }
        return columns;
    }

    private static async Task EnsureLegacyColumnAsync(
        SqliteConnection connection,
        ISet<string> columns,
        string columnName)
    {
        if (columns.Contains(columnName))
        {
            return;
        }

        var allowedColumns = new HashSet<string>(StringComparer.Ordinal)
        {
            "allure", "immersion", "rationality", "illumination"
        };
        if (!allowedColumns.Contains(columnName))
        {
            throw new InvalidOperationException("Unsupported database column migration.");
        }

        var maximum = string.Equals(columnName, "allure", StringComparison.Ordinal) ? 3 : 5;
        var alter = connection.CreateCommand();
        alter.CommandText = $"ALTER TABLE media_entries ADD COLUMN {columnName} INTEGER NULL CHECK ({columnName} IS NULL OR {columnName} BETWEEN 1 AND {maximum});";
        await alter.ExecuteNonQueryAsync();
        columns.Add(columnName);
    }

    internal static async Task<int> GetSchemaVersionAsync(SqliteConnection connection)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = "PRAGMA user_version;";
        return Convert.ToInt32(await command.ExecuteScalarAsync());
    }

    private static async Task<bool> UsesLegacyAllureConstraintAsync(SqliteConnection connection, string tableName)
    {
        var command = connection.CreateCommand();
        command.CommandText = "SELECT sql FROM sqlite_master WHERE type='table' AND name=$tableName;";
        command.Parameters.AddWithValue("$tableName", tableName);
        var schema = await command.ExecuteScalarAsync() as string;
        return schema?.Contains("allure BETWEEN 1 AND 5", StringComparison.OrdinalIgnoreCase) == true;
    }

    private static async Task RepairLegacyActiveExperiencesAsync(SqliteConnection connection)
    {
        var command = connection.CreateCommand();
        command.CommandText = """
            UPDATE experiences AS legacy
            SET started_on = substr(legacy.created_at, 1, 10)
            WHERE legacy.id = legacy.work_id || '-legacy-1'
              AND legacy.started_on IS NULL
              AND legacy.completed_on IS NULL
              AND EXISTS (
                  SELECT 1 FROM works AS work
                  WHERE work.id = legacy.work_id AND work.status = 'in_progress'
              )
              AND NOT EXISTS (
                  SELECT 1 FROM experiences AS active
                  WHERE active.work_id = legacy.work_id
                    AND active.id <> legacy.id
                    AND active.started_on IS NOT NULL
                    AND active.completed_on IS NULL
              );
            """;
        await command.ExecuteNonQueryAsync();
    }

    private static async Task MigrateToVersion2Async(SqliteConnection connection)
    {
        var begin = connection.CreateCommand();
        begin.CommandText = "BEGIN IMMEDIATE;";
        await begin.ExecuteNonQueryAsync();
        try
        {
            await RepairLegacyActiveExperiencesAsync(connection);

            var updateVersion = connection.CreateCommand();
            updateVersion.CommandText = "PRAGMA user_version = 2;";
            await updateVersion.ExecuteNonQueryAsync();

            var commit = connection.CreateCommand();
            commit.CommandText = "COMMIT;";
            await commit.ExecuteNonQueryAsync();
        }
        catch
        {
            var rollback = connection.CreateCommand();
            rollback.CommandText = "ROLLBACK;";
            await rollback.ExecuteNonQueryAsync();
            throw;
        }
    }

    private static async Task MigrateToVersion3Async(
        SqliteConnection connection,
        ISet<string> workColumns)
    {
        var begin = connection.CreateCommand();
        begin.CommandText = "BEGIN IMMEDIATE;";
        await begin.ExecuteNonQueryAsync();
        try
        {
            await EnsureWorkColumnAsync(connection, workColumns, "author");

            var updateVersion = connection.CreateCommand();
            updateVersion.CommandText = "PRAGMA user_version = 3;";
            await updateVersion.ExecuteNonQueryAsync();

            var commit = connection.CreateCommand();
            commit.CommandText = "COMMIT;";
            await commit.ExecuteNonQueryAsync();
        }
        catch
        {
            var rollback = connection.CreateCommand();
            rollback.CommandText = "ROLLBACK;";
            await rollback.ExecuteNonQueryAsync();
            throw;
        }
    }

    private static async Task MigrateToVersion4Async(SqliteConnection connection)
    {
        await using var transaction = await connection.BeginTransactionAsync();
        var command = connection.CreateCommand();
        command.Transaction = (SqliteTransaction)transaction;
        command.CommandText = """
            CREATE TABLE IF NOT EXISTS work_thoughts (
                work_id TEXT NOT NULL PRIMARY KEY REFERENCES works(id) ON DELETE CASCADE,
                origin TEXT NULL,
                updated_at TEXT NOT NULL
            );

            CREATE TABLE IF NOT EXISTS thought_notes (
                id TEXT PRIMARY KEY,
                work_id TEXT NOT NULL REFERENCES works(id) ON DELETE CASCADE,
                content TEXT NOT NULL,
                location TEXT NULL,
                logged_on TEXT NOT NULL,
                created_at TEXT NOT NULL,
                updated_at TEXT NOT NULL
            );

            CREATE INDEX IF NOT EXISTS ix_thought_notes_work_date
                ON thought_notes (work_id, logged_on, created_at, id);
            PRAGMA user_version = 4;
            """;
        await command.ExecuteNonQueryAsync();
        await transaction.CommitAsync();
    }

    private static async Task MigrateToVersion1Async(SqliteConnection connection)
    {
        var disableForeignKeys = connection.CreateCommand();
        disableForeignKeys.CommandText = "PRAGMA foreign_keys = OFF;";
        await disableForeignKeys.ExecuteNonQueryAsync();

        var begin = connection.CreateCommand();
        begin.CommandText = "BEGIN IMMEDIATE;";
        await begin.ExecuteNonQueryAsync();
        try
        {
            if (await UsesLegacyAllureConstraintAsync(connection, "media_entries"))
            {
                await RebuildLegacyEntriesAsync(connection);
            }
            if (await UsesLegacyAllureConstraintAsync(connection, "experiences"))
            {
                await RebuildExperiencesAsync(connection);
            }

            var finalizeSchema = connection.CreateCommand();
            finalizeSchema.CommandText = """
                CREATE UNIQUE INDEX IF NOT EXISTS ux_experiences_one_active
                    ON experiences (work_id) WHERE started_on IS NOT NULL AND completed_on IS NULL;
                CREATE INDEX IF NOT EXISTS ix_experiences_work_date
                    ON experiences (work_id, completed_on DESC, created_at DESC);
                PRAGMA user_version = 1;
                """;
            await finalizeSchema.ExecuteNonQueryAsync();

            var foreignKeyCheck = connection.CreateCommand();
            foreignKeyCheck.CommandText = "PRAGMA foreign_key_check;";
            await using (var reader = await foreignKeyCheck.ExecuteReaderAsync())
            {
                if (await reader.ReadAsync())
                {
                    throw new InvalidOperationException("Database migration failed its foreign-key integrity check.");
                }
            }

            var commit = connection.CreateCommand();
            commit.CommandText = "COMMIT;";
            await commit.ExecuteNonQueryAsync();
        }
        catch
        {
            var rollback = connection.CreateCommand();
            rollback.CommandText = "ROLLBACK;";
            await rollback.ExecuteNonQueryAsync();
            throw;
        }
        finally
        {
            var enableForeignKeys = connection.CreateCommand();
            enableForeignKeys.CommandText = "PRAGMA foreign_keys = ON;";
            await enableForeignKeys.ExecuteNonQueryAsync();
        }

    }

    private static async Task RebuildLegacyEntriesAsync(SqliteConnection connection)
    {
        var command = connection.CreateCommand();
        command.CommandText = """
            DROP TABLE IF EXISTS media_entries_v1;
            CREATE TABLE media_entries_v1 (
                id TEXT PRIMARY KEY,
                title TEXT NOT NULL,
                kind TEXT NOT NULL CHECK (kind IN ('book', 'screen')),
                status TEXT NULL CHECK (status IS NULL OR status IN ('planned', 'in_progress', 'completed')),
                completed_on TEXT NULL,
                rating INTEGER NULL CHECK (rating IS NULL OR rating BETWEEN 1 AND 5),
                allure INTEGER NULL CHECK (allure IS NULL OR allure BETWEEN 1 AND 3),
                immersion INTEGER NULL CHECK (immersion IS NULL OR immersion BETWEEN 1 AND 5),
                rationality INTEGER NULL CHECK (rationality IS NULL OR rationality BETWEEN 1 AND 5),
                illumination INTEGER NULL CHECK (illumination IS NULL OR illumination BETWEEN 1 AND 5),
                notes TEXT NULL,
                created_at TEXT NOT NULL,
                updated_at TEXT NOT NULL
            );
            INSERT INTO media_entries_v1
                (id, title, kind, status, completed_on, rating, allure, immersion, rationality, illumination, notes, created_at, updated_at)
            SELECT id, title, kind, status, completed_on, rating,
                   CASE WHEN allure > 3 THEN 3 ELSE allure END,
                   immersion, rationality, illumination, notes, created_at, updated_at
            FROM media_entries;
            DROP TABLE media_entries;
            ALTER TABLE media_entries_v1 RENAME TO media_entries;
            """;
        await command.ExecuteNonQueryAsync();
    }

    private static async Task RebuildExperiencesAsync(SqliteConnection connection)
    {
        var command = connection.CreateCommand();
        command.CommandText = """
            DROP TABLE IF EXISTS experiences_v1;
            CREATE TABLE experiences_v1 (
                id TEXT PRIMARY KEY,
                work_id TEXT NOT NULL REFERENCES works(id) ON DELETE CASCADE,
                started_on TEXT NULL,
                completed_on TEXT NULL,
                allure INTEGER NULL CHECK (allure IS NULL OR allure BETWEEN 1 AND 3),
                immersion INTEGER NULL CHECK (immersion IS NULL OR immersion BETWEEN 1 AND 5),
                rationality INTEGER NULL CHECK (rationality IS NULL OR rationality BETWEEN 1 AND 5),
                illumination INTEGER NULL CHECK (illumination IS NULL OR illumination BETWEEN 1 AND 5),
                notes TEXT NULL,
                created_at TEXT NOT NULL,
                updated_at TEXT NOT NULL
            );
            INSERT INTO experiences_v1
                (id, work_id, started_on, completed_on, allure, immersion, rationality, illumination, notes, created_at, updated_at)
            SELECT id, work_id, started_on, completed_on,
                   CASE WHEN allure > 3 THEN 3 ELSE allure END,
                   immersion, rationality, illumination, notes, created_at, updated_at
            FROM experiences;
            DROP TABLE experiences;
            ALTER TABLE experiences_v1 RENAME TO experiences;
            """;
        await command.ExecuteNonQueryAsync();
    }

    private static async Task EnsureExperienceColumnAsync(
        SqliteConnection connection,
        ISet<string> columns,
        string columnName)
    {
        if (!string.Equals(columnName, "started_on", StringComparison.Ordinal))
        {
            throw new InvalidOperationException("Unsupported experience column migration.");
        }
        if (columns.Contains(columnName))
        {
            return;
        }

        var alter = connection.CreateCommand();
        alter.CommandText = "ALTER TABLE experiences ADD COLUMN started_on TEXT NULL;";
        await alter.ExecuteNonQueryAsync();
        columns.Add(columnName);
    }

    private static async Task EnsureWorkColumnAsync(
        SqliteConnection connection,
        ISet<string> columns,
        string columnName)
    {
        if (columns.Contains(columnName))
        {
            return;
        }

        var definition = columnName switch
        {
            "subtitle" => "subtitle TEXT NULL",
            "author" => "author TEXT NULL",
            "total_episodes" => "total_episodes INTEGER NULL CHECK (total_episodes IS NULL OR total_episodes > 0)",
            _ => throw new InvalidOperationException("Unsupported work column migration.")
        };

        var alter = connection.CreateCommand();
        alter.CommandText = $"ALTER TABLE works ADD COLUMN {definition};";
        await alter.ExecuteNonQueryAsync();
        columns.Add(columnName);
    }

}
