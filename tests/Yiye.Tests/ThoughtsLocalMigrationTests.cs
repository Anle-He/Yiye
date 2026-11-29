using System.Text.Json;
using Microsoft.Data.Sqlite;
using Yiye.Data;

namespace Yiye.Tests;

public sealed class ThoughtsLocalMigrationTests
{
    [Fact]
    [Trait("Category", "LocalData")]
    public async Task ExistingLibraryCopyMigratesWithoutChangingAnyHistoricalRows()
    {
        var sourcePath = new DataPaths().DatabasePath;
        Assert.True(File.Exists(sourcePath), "The local library must exist for this opt-in verification.");
        var root = Path.Combine(Path.GetTempPath(), "Yiye-Migration-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        var copy = new Database(Path.Combine(root, "records.db"), pooling: false);
        try
        {
            using (var source = new SqliteConnection(new SqliteConnectionStringBuilder
            { DataSource = sourcePath, Mode = SqliteOpenMode.ReadOnly, Pooling = false }.ToString()))
            using (var destination = new SqliteConnection(copy.ConnectionString))
            {
                source.Open();
                destination.Open();
                source.BackupDatabase(destination);
            }
            var before = await SnapshotAsync(copy.ConnectionString);
            var oldVersion = await VersionAsync(copy.ConnectionString);
            await copy.InitializeAsync();
            Assert.Equal(4L, await VersionAsync(copy.ConnectionString));
            var after = await SnapshotAsync(copy.ConnectionString);
            foreach (var (table, rows) in before)
                Assert.True(rows.SequenceEqual(after[table]), $"Historical rows changed in {table}.");
            if (oldVersion < 4)
            {
                Assert.True(File.Exists(copy.MigrationBackupPath));
                var backupConnection = new SqliteConnectionStringBuilder
                { DataSource = copy.MigrationBackupPath, Mode = SqliteOpenMode.ReadOnly, Pooling = false }.ToString();
                Assert.Equal(oldVersion, await VersionAsync(backupConnection));
                var backup = await SnapshotAsync(backupConnection);
                foreach (var (table, rows) in before)
                    Assert.True(rows.SequenceEqual(backup[table]), $"Backup differs in {table}.");
            }
            await using var check = new SqliteConnection(copy.ConnectionString);
            await check.OpenAsync();
            var command = check.CreateCommand();
            command.CommandText = "PRAGMA integrity_check;";
            Assert.Equal("ok", await command.ExecuteScalarAsync());
            command.CommandText = "PRAGMA foreign_key_check;";
            Assert.Null(await command.ExecuteScalarAsync());
            Console.WriteLine($"Verified local copy migration v{oldVersion}->v4: {before.Sum(table => table.Value.Count)} historical rows in {before.Count} tables unchanged.");
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    private static async Task<long> VersionAsync(string connectionString)
    {
        await using var connection = new SqliteConnection(connectionString);
        await connection.OpenAsync();
        var command = connection.CreateCommand();
        command.CommandText = "PRAGMA user_version;";
        return Convert.ToInt64(await command.ExecuteScalarAsync());
    }

    private static async Task<Dictionary<string, List<string>>> SnapshotAsync(string connectionString)
    {
        await using var connection = new SqliteConnection(connectionString);
        await connection.OpenAsync();
        var result = new Dictionary<string, List<string>>();
        foreach (var table in new[] { "works", "experiences", "progress_entries", "work_covers", "media_entries" })
        {
            var command = connection.CreateCommand();
            command.CommandText = $"SELECT * FROM {table} ORDER BY id;";
            var rows = new List<string>();
            await using var reader = await command.ExecuteReaderAsync();
            while (await reader.ReadAsync())
            {
                var values = new object[reader.FieldCount];
                reader.GetValues(values);
                rows.Add(JsonSerializer.Serialize(values));
            }
            result.Add(table, rows);
        }
        return result;
    }
}
