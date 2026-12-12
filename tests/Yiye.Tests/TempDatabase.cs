using Microsoft.Data.Sqlite;
using Yiye.Data;

namespace Yiye.Tests;

internal sealed class TempDatabase : IAsyncDisposable
{
    private TempDatabase(string root, Database database)
    {
        Root = root;
        Database = database;
        Works = new(database);
        Experiences = new(database);
        Covers = new(database);
        Dashboard = new(database);
    }

    public string Root { get; }
    public Database Database { get; }
    public WorkRepository Works { get; }
    public ExperienceRepository Experiences { get; }
    public CoverRepository Covers { get; }
    public DashboardQueries Dashboard { get; }

    private const string DirectoryPrefix = "Yiye-Tests-";

    internal static string CreateTestDirectory() =>
        Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), DirectoryPrefix + Guid.NewGuid().ToString("N"))).FullName;

    public static async Task<TempDatabase> CreateAsync()
    {
        var root = CreateTestDirectory();
        try
        {
            var database = new Database(Path.Combine(root, "records.db"), pooling: false);
            await database.InitializeAsync();
            return new TempDatabase(root, database);
        }
        catch
        {
            await DeleteDirectoryAsync(root);
            throw;
        }
    }

    public async Task SeedHistoricalProgressAsync(string experienceId, DateOnly loggedOn)
    {
        await using var connection = new SqliteConnection(Database.ConnectionString);
        await connection.OpenAsync();
        var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO progress_entries (id, experience_id, logged_on, metric, amount, notes, created_at, updated_at)
            VALUES ($id, $experienceId, $loggedOn, 'duration', 1, NULL, $createdAt, $updatedAt);
            """;
        var now = DateTimeOffset.UtcNow.ToString("O");
        command.Parameters.AddWithValue("$id", Guid.NewGuid().ToString("N"));
        command.Parameters.AddWithValue("$experienceId", experienceId);
        command.Parameters.AddWithValue("$loggedOn", loggedOn.ToString("yyyy-MM-dd"));
        command.Parameters.AddWithValue("$createdAt", now);
        command.Parameters.AddWithValue("$updatedAt", now);
        await command.ExecuteNonQueryAsync();
    }

    public async Task<long> CountHistoricalProgressAsync(string experienceId)
    {
        await using var connection = new SqliteConnection(Database.ConnectionString);
        await connection.OpenAsync();
        var command = connection.CreateCommand();
        command.CommandText = "SELECT COUNT(*) FROM progress_entries WHERE experience_id = $experienceId;";
        command.Parameters.AddWithValue("$experienceId", experienceId);
        return (long)(await command.ExecuteScalarAsync() ?? 0L);
    }

    public ValueTask DisposeAsync() => DeleteDirectoryAsync(Root);

    internal static async ValueTask DeleteDirectoryAsync(string directory)
    {
        var resolvedRoot = Path.GetFullPath(directory);
        var tempRoot = Path.TrimEndingDirectorySeparator(Path.GetFullPath(Path.GetTempPath()));
        var name = Path.GetFileName(resolvedRoot);
        if (!string.Equals(Path.GetDirectoryName(resolvedRoot), tempRoot, StringComparison.OrdinalIgnoreCase)
            || !name.StartsWith(DirectoryPrefix, StringComparison.Ordinal)
            || !Guid.TryParseExact(name.AsSpan(DirectoryPrefix.Length), "N", out _))
        {
            throw new InvalidOperationException("Refusing to remove an unexpected test directory.");
        }
        for (var attempt = 0; ; attempt++)
        {
            try
            {
                Directory.Delete(resolvedRoot, recursive: true);
                return;
            }
            catch (IOException exception) when (attempt < 5 && (exception.HResult & 0xffff) is 32 or 33)
            {
                // Windows can release a closed SQLite file handle after the dispose continuation.
                // A persistent handle leak still fails after the bounded retry.
                await Task.Delay(100);
            }
        }
    }
}
