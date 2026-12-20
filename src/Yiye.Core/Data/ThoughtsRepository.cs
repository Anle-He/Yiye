using System.Globalization;
using Microsoft.Data.Sqlite;
using Yiye.Models;

namespace Yiye.Data;

public sealed class ThoughtsRepository(Database database) : SqliteStore(database)
{
    private readonly WorkRepository _works = new(database);

    public async Task<WorkThoughts?> GetWorkThoughtsAsync(string workId)
    {
        var work = await _works.GetWorkAsync(workId);
        if (work is null) return null;

        await using var connection = await OpenAsync();
        var (origin, notes) = await ReadThreadAsync(connection, workId);
        return new(work, origin, notes);
    }

    // A single latest row supplies content, date and location even when several notes share a day.
    internal const string SummarySelect = """
        SELECT t.work_id, t.origin, t.updated_at, latest.logged_on, latest.location, latest.content,
               (SELECT COUNT(*) FROM thought_notes n WHERE n.work_id = t.work_id) AS note_count
        FROM work_thoughts t
        LEFT JOIN thought_notes latest ON latest.id = (
            SELECT n.id FROM thought_notes n WHERE n.work_id = t.work_id
            ORDER BY n.logged_on DESC, n.created_at DESC, n.id DESC LIMIT 1
        )
        WHERE t.origin IS NOT NULL OR latest.id IS NOT NULL
        """;

    internal static async Task<(string? Origin, IReadOnlyList<ThoughtNote> Notes)> ReadThreadAsync(
        SqliteConnection connection, string workId, bool newestFirst = false, int? limit = null, int offset = 0)
    {
        await using var originCommand = connection.CreateCommand();
        originCommand.CommandText = "SELECT origin FROM work_thoughts WHERE work_id = $workId;";
        originCommand.Parameters.AddWithValue("$workId", workId);
        var origin = await originCommand.ExecuteScalarAsync() as string;

        var order = newestFirst ? "logged_on DESC, created_at DESC, id DESC" : "logged_on, created_at, id";
        await using var command = connection.CreateCommand();
        command.CommandText = $$"""
            SELECT id, work_id, content, location, logged_on, created_at, updated_at
            FROM thought_notes WHERE work_id = $workId
            ORDER BY {{order}} LIMIT $limit OFFSET $offset;
            """;
        command.Parameters.AddWithValue("$workId", workId);
        BindPage(command, limit, offset);
        var notes = new List<ThoughtNote>();
        await using var reader = await command.ExecuteReaderAsync();
        while (await reader.ReadAsync()) notes.Add(ReadNote(reader));
        return (origin, notes);
    }

    public async Task<List<ThoughtSummary>> GetSummariesAsync() =>
        await GetSummariesAsync(await _works.GetWorksAsync());

    public async Task<List<ThoughtSummary>> GetSummariesAsync(IReadOnlyList<MediaWork> knownWorks, string? query = null)
    {
        var works = knownWorks.ToDictionary(work => work.Id, StringComparer.Ordinal);
        var summaries = new List<ThoughtSummary>();
        await using var connection = await OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = $$"""
            SELECT s.work_id, s.origin, s.content, s.note_count, s.updated_at
            FROM ({{SummarySelect}}) s
            JOIN works w ON w.id = s.work_id
            WHERE $query IS NULL
               OR contains_ordinal_ignore_case(w.title, $query)
               OR contains_ordinal_ignore_case(w.subtitle, $query)
               OR contains_ordinal_ignore_case(w.author, $query)
               OR contains_ordinal_ignore_case(s.origin, $query)
               OR EXISTS (
                   SELECT 1 FROM thought_notes n WHERE n.work_id = s.work_id
                     AND (contains_ordinal_ignore_case(n.content, $query)
                          OR contains_ordinal_ignore_case(n.location, $query)))
            ORDER BY s.updated_at DESC, s.work_id;
            """;
        command.Parameters.AddWithValue("$query", string.IsNullOrWhiteSpace(query) ? DBNull.Value : query.Trim());
        await using var reader = await command.ExecuteReaderAsync();
        while (await reader.ReadAsync())
        {
            if (!works.TryGetValue(reader.GetString(0), out var work)) continue;
            summaries.Add(new(work,
                reader.IsDBNull(1) ? null : reader.GetString(1),
                reader.IsDBNull(2) ? null : reader.GetString(2),
                reader.GetInt32(3),
                DateTimeOffset.Parse(reader.GetString(4), CultureInfo.InvariantCulture)));
        }
        return summaries;
    }

    public async Task SaveOriginAsync(string workId, string? origin)
    {
        await using var connection = await OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO work_thoughts (work_id, origin, updated_at)
            VALUES ($workId, $origin, $updatedAt)
            ON CONFLICT(work_id) DO UPDATE SET
                origin = excluded.origin, updated_at = MAX(work_thoughts.updated_at, excluded.updated_at);
            """;
        command.Parameters.AddWithValue("$workId", workId);
        command.Parameters.AddWithValue("$origin", string.IsNullOrWhiteSpace(origin) ? DBNull.Value : origin);
        command.Parameters.AddWithValue("$updatedAt", Timestamp(DateTimeOffset.UtcNow));
        await command.ExecuteNonQueryAsync();
    }

    public async Task AddNoteAsync(ThoughtNote note)
    {
        ValidateNote(note);
        await using var connection = await OpenAsync();
        await using var transaction = (SqliteTransaction)await connection.BeginTransactionAsync();
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            INSERT INTO thought_notes (id, work_id, content, location, logged_on, created_at, updated_at)
            VALUES ($id, $workId, $content, $location, $loggedOn, $createdAt, $updatedAt);
            """;
        BindNote(command, note);
        command.Parameters.AddWithValue("$createdAt", Timestamp(note.CreatedAt));
        await command.ExecuteNonQueryAsync();
        await TouchWorkThoughtsAsync(connection, transaction, note.WorkId, note.UpdatedAt);
        await transaction.CommitAsync();
    }

    public async Task UpdateNoteAsync(ThoughtNote note)
    {
        ValidateNote(note);
        await using var connection = await OpenAsync();
        await using var transaction = (SqliteTransaction)await connection.BeginTransactionAsync();
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            UPDATE thought_notes
            SET content = $content, location = $location, logged_on = $loggedOn, updated_at = $updatedAt
            WHERE id = $id AND work_id = $workId;
            """;
        BindNote(command, note);
        if (await command.ExecuteNonQueryAsync() != 1)
            throw new InvalidOperationException("未找到这部作品的随记，无法保存修改。");
        await TouchWorkThoughtsAsync(connection, transaction, note.WorkId, note.UpdatedAt);
        await transaction.CommitAsync();
    }

    public async Task DeleteNoteAsync(string noteId, string workId)
    {
        await using var connection = await OpenAsync();
        await using var transaction = (SqliteTransaction)await connection.BeginTransactionAsync();
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "DELETE FROM thought_notes WHERE id = $id AND work_id = $workId;";
        command.Parameters.AddWithValue("$id", noteId);
        command.Parameters.AddWithValue("$workId", workId);
        if (await command.ExecuteNonQueryAsync() > 0)
            await TouchWorkThoughtsAsync(connection, transaction, workId, DateTimeOffset.UtcNow);
        await transaction.CommitAsync();
    }

    private static async Task TouchWorkThoughtsAsync(
        SqliteConnection connection, SqliteTransaction transaction, string workId, DateTimeOffset updatedAt)
    {
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            INSERT INTO work_thoughts (work_id, origin, updated_at) VALUES ($workId, NULL, $updatedAt)
            ON CONFLICT(work_id) DO UPDATE SET updated_at = MAX(work_thoughts.updated_at, excluded.updated_at);
            """;
        command.Parameters.AddWithValue("$workId", workId);
        command.Parameters.AddWithValue("$updatedAt", Timestamp(updatedAt));
        await command.ExecuteNonQueryAsync();
    }

    private static void ValidateNote(ThoughtNote note)
    {
        if (string.IsNullOrWhiteSpace(note.Content))
            throw new ArgumentException("请写下一句随记。", nameof(note));
    }

    private static void BindNote(SqliteCommand command, ThoughtNote note)
    {
        command.Parameters.AddWithValue("$id", note.Id);
        command.Parameters.AddWithValue("$workId", note.WorkId);
        command.Parameters.AddWithValue("$content", note.Content);
        command.Parameters.AddWithValue("$location", string.IsNullOrWhiteSpace(note.Location) ? DBNull.Value : note.Location);
        command.Parameters.AddWithValue("$loggedOn", note.LoggedOn.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
        command.Parameters.AddWithValue("$updatedAt", Timestamp(note.UpdatedAt));
    }

    private static string Timestamp(DateTimeOffset value) => value.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture);

    private static ThoughtNote ReadNote(SqliteDataReader reader) => new()
    {
        Id = reader.GetString(0),
        WorkId = reader.GetString(1),
        Content = reader.GetString(2),
        Location = reader.IsDBNull(3) ? null : reader.GetString(3),
        LoggedOn = DateOnly.Parse(reader.GetString(4), CultureInfo.InvariantCulture),
        CreatedAt = DateTimeOffset.Parse(reader.GetString(5), CultureInfo.InvariantCulture),
        UpdatedAt = DateTimeOffset.Parse(reader.GetString(6), CultureInfo.InvariantCulture)
    };
}
