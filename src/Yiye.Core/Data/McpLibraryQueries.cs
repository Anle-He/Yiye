using System.Globalization;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using Yiye.Models;

namespace Yiye.Data;

public sealed record McpWorkSummary(
    string Id,
    string Title,
    string? Subtitle,
    string? Author,
    string Kind,
    string Status,
    int CompletedCount,
    double? AggregateRank,
    DateOnly? LatestActivityOn,
    string[] Tags);

public sealed record McpTagSummary(
    string Id,
    string Name,
    string Kind,
    int WorkCount,
    double? AverageRank);

public sealed record McpLibraryCounts(
    int TotalWorks,
    int BookCount,
    int ScreenCount,
    int CompletedWorkCount,
    int CompletedBookCount,
    int CompletedScreenCount,
    int InProgressWorkCount,
    int PlannedWorkCount,
    int CompletedRecordCount,
    int WorksWithThoughtsCount);

public sealed record McpAuthorSummary(string Author, int WorkCount, int RatingCount, double Score);

public sealed record McpLibraryOverview(
    McpLibraryCounts Counts,
    McpWorkSummary[] InProgressWorks,
    McpWorkSummary[] TopBooks,
    McpWorkSummary[] TopScreens,
    McpAuthorSummary[] TopAuthors);

public sealed record McpRecordDetail(
    string RecordId,
    string WorkId,
    string WorkTitle,
    string? WorkSubtitle,
    string? WorkAuthor,
    string WorkKind,
    DateOnly? StartedOn,
    DateOnly? CompletedOn,
    double? Rank,
    int? Allure,
    int? Immersion,
    int? Rationality,
    int? Illumination,
    string? Notes,
    int ProgressEntryCount);

public sealed record McpWorkThoughts(
    McpWorkSummary Work,
    string? Origin,
    IReadOnlyList<ThoughtNote> Notes);

public sealed record McpThoughtHit(
    string WorkId,
    string WorkTitle,
    string? WorkSubtitle,
    string? WorkAuthor,
    string WorkKind,
    string MatchType,
    string? NoteId,
    DateOnly? LoggedOn,
    string? Location,
    string? Content,
    string? Origin,
    int? NoteCount,
    DateTimeOffset UpdatedAt);

public sealed class McpLibraryQueries(Database database) : SqliteStore(database)
{
    private static readonly string SummaryProjection = $$"""
        SELECT w.id, w.title, w.subtitle, w.author, w.kind,
               {{WorkStatusSql.ForWork("w.id")}} AS status,
               COUNT(e.completed_on) AS completed_count,
               {{WorkSummarySql.RatedCount}} AS rated_count,
               {{WorkSummarySql.DisplayedRank}} AS aggregate_rank,
               MAX(e.completed_on) AS latest_activity,
               w.created_at,
               (SELECT json_group_array(name)
                FROM (SELECT t.name FROM work_tags wt
                      JOIN tags t ON t.id = wt.tag_id
                      WHERE wt.work_id = w.id ORDER BY t.normalized_name)) AS tags
        FROM works w
        LEFT JOIN experiences e ON e.work_id = w.id
        """;

    public async Task<McpLibraryOverview> GetOverviewAsync(int authorLimit = 8, int topWorksLimit = 5)
    {
        var clampedAuthors = Math.Clamp(authorLimit, 1, 20);
        var clampedWorks = Math.Clamp(topWorksLimit, 1, 20);
        await using var connection = await OpenAsync();

        var counts = await ReadCountsAsync(connection);
        var inProgress = await ReadWorkSummariesAsync(connection, $$"""
            WITH summaries AS (
                {{SummaryProjection}}
                GROUP BY w.id
            )
            SELECT id, title, subtitle, author, kind, status, completed_count, aggregate_rank, latest_activity, tags
            FROM summaries
            WHERE status = 'in_progress'
            ORDER BY COALESCE(latest_activity, substr(created_at, 1, 10)) DESC, created_at DESC, id
            LIMIT 20;
            """);

        var topBooks = await ReadTopWorksAsync(connection, "book", clampedWorks);
        var topScreens = await ReadTopWorksAsync(connection, "screen", clampedWorks);
        var topAuthors = await ReadTopAuthorsAsync(connection, clampedAuthors);

        return new McpLibraryOverview(counts, inProgress, topBooks, topScreens, topAuthors);
    }

    public async Task<IReadOnlyList<McpWorkSummary>> SearchWorksAsync(
        string? query,
        string? kind,
        string? status,
        DateOnly? completedFrom,
        DateOnly? completedTo,
        double? minRank,
        string? sort,
        int limit,
        int offset,
        string? tag = null)
    {
        var orderBy = sort switch
        {
            "rating" => "aggregate_rank IS NULL ASC, aggregate_rank DESC, rated_count DESC, COALESCE(latest_activity, substr(created_at, 1, 10)) DESC, id",
            "title" => "title COLLATE NOCASE ASC, id",
            _ => "COALESCE(latest_activity, substr(created_at, 1, 10)) DESC, created_at DESC, id"
        };
        var tagKey = TagRepository.NormalizeLookupKey(tag);

        await using var connection = await OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = $$"""
            WITH summaries AS (
                {{SummaryProjection}}
                WHERE ($kind IS NULL OR w.kind = $kind)
                  AND ($status IS NULL OR {{WorkStatusSql.ForWork("w.id")}} = $status)
                  AND ($tag IS NULL
                       OR EXISTS (
                           SELECT 1 FROM work_tags wt
                           JOIN tags t ON t.id = wt.tag_id
                           WHERE wt.work_id = w.id AND t.normalized_name = $tag
                       ))
                  AND ($completedFrom IS NULL AND $completedTo IS NULL
                       OR EXISTS (
                           SELECT 1 FROM experiences ce
                           WHERE ce.work_id = w.id
                             AND ce.completed_on IS NOT NULL
                             AND ($completedFrom IS NULL OR ce.completed_on >= $completedFrom)
                             AND ($completedTo IS NULL OR ce.completed_on <= $completedTo)
                       ))
                  AND ($query IS NULL
                       OR contains_ordinal_ignore_case(w.title, $query)
                       OR contains_ordinal_ignore_case(w.subtitle, $query)
                       OR contains_ordinal_ignore_case(w.author, $query))
                GROUP BY w.id
            )
            SELECT id, title, subtitle, author, kind, status, completed_count, aggregate_rank, latest_activity, tags
            FROM summaries
            WHERE ($minRank IS NULL OR aggregate_rank >= $minRank)
            ORDER BY {{orderBy}}
            LIMIT $limit OFFSET $offset;
            """;
        command.Parameters.AddWithValue("$query", string.IsNullOrEmpty(query) ? DBNull.Value : query);
        command.Parameters.AddWithValue("$kind", (object?)kind ?? DBNull.Value);
        command.Parameters.AddWithValue("$status", (object?)status ?? DBNull.Value);
        command.Parameters.AddWithValue("$tag", (object?)tagKey ?? DBNull.Value);
        command.Parameters.AddWithValue("$completedFrom", FormatDate(completedFrom));
        command.Parameters.AddWithValue("$completedTo", FormatDate(completedTo));
        command.Parameters.AddWithValue("$minRank", minRank.HasValue ? minRank.Value : DBNull.Value);
        BindPage(command, limit, offset);

        var results = new List<McpWorkSummary>();
        await using var reader = await command.ExecuteReaderAsync();
        while (await reader.ReadAsync())
        {
            results.Add(ReadWorkSummary(reader));
        }
        return results;
    }

    public async Task<IReadOnlyList<McpTagSummary>> ListTagsAsync(string? kind, int limit, int offset)
    {
        await using var connection = await OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = $$"""
            WITH work_ranks AS (
                SELECT w.id AS work_id, {{WorkSummarySql.DisplayedRank}} AS aggregate_rank
                FROM works w
                LEFT JOIN experiences e ON e.work_id = w.id
                GROUP BY w.id
            )
            SELECT t.id, t.name, t.kind,
                   COUNT(wt.work_id) AS work_count,
                   ROUND(AVG(wr.aggregate_rank), 1) AS avg_rank
            FROM tags t
            LEFT JOIN work_tags wt ON wt.tag_id = t.id
            LEFT JOIN work_ranks wr ON wr.work_id = wt.work_id
            WHERE ($kind IS NULL OR t.kind = $kind)
            GROUP BY t.id
            ORDER BY work_count DESC, t.normalized_name ASC, t.id
            LIMIT $limit OFFSET $offset;
            """;
        command.Parameters.AddWithValue("$kind", (object?)kind ?? DBNull.Value);
        BindPage(command, limit, offset);

        var results = new List<McpTagSummary>();
        await using var reader = await command.ExecuteReaderAsync();
        while (await reader.ReadAsync())
        {
            results.Add(new McpTagSummary(
                reader.GetString(0),
                reader.GetString(1),
                reader.GetString(2),
                reader.GetInt32(3),
                reader.IsDBNull(4) ? null : reader.GetDouble(4)));
        }
        return results;
    }

    public async Task<McpWorkSummary?> GetWorkSummaryAsync(string workId)
    {
        await using var connection = await OpenAsync();
        return await ReadSingleWorkSummaryAsync(connection, workId);
    }

    public async Task<IReadOnlyList<McpRecordDetail>> SearchRecordsAsync(
        string? query,
        string? kind,
        bool? completedOnly,
        DateOnly? completedFrom,
        DateOnly? completedTo,
        double? minRank,
        int limit,
        int offset)
    {
        await using var connection = await OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT e.id, w.id, w.title, w.subtitle, w.author, w.kind,
                   e.started_on, e.completed_on,
                   ROUND(calculate_rank(e.allure, e.immersion, e.rationality, e.illumination), 1) AS rank,
                   e.allure, e.immersion, e.rationality, e.illumination,
                   e.notes,
                   (SELECT COUNT(*) FROM progress_entries p WHERE p.experience_id = e.id) AS progress_entry_count
            FROM experiences e
            JOIN works w ON w.id = e.work_id
            WHERE ($kind IS NULL OR w.kind = $kind)
              AND ($completedOnly IS NULL
                   OR ($completedOnly = 1 AND e.completed_on IS NOT NULL)
                   OR ($completedOnly = 0 AND e.completed_on IS NULL))
              AND ($completedFrom IS NULL OR (e.completed_on IS NOT NULL AND e.completed_on >= $completedFrom))
              AND ($completedTo IS NULL OR (e.completed_on IS NOT NULL AND e.completed_on <= $completedTo))
              AND ($minRank IS NULL OR (e.completed_on IS NOT NULL
                   AND ROUND(calculate_rank(e.allure, e.immersion, e.rationality, e.illumination), 1) >= $minRank))
              AND ($query IS NULL
                   OR contains_ordinal_ignore_case(e.notes, $query)
                   OR contains_ordinal_ignore_case(w.title, $query)
                   OR contains_ordinal_ignore_case(w.subtitle, $query)
                   OR contains_ordinal_ignore_case(w.author, $query))
            ORDER BY COALESCE(e.completed_on, e.started_on, substr(e.created_at, 1, 10)) DESC, e.created_at DESC, e.id
            LIMIT $limit OFFSET $offset;
            """;
        command.Parameters.AddWithValue("$query", string.IsNullOrEmpty(query) ? DBNull.Value : query);
        command.Parameters.AddWithValue("$kind", (object?)kind ?? DBNull.Value);
        command.Parameters.AddWithValue("$completedOnly", completedOnly.HasValue ? (completedOnly.Value ? 1 : 0) : DBNull.Value);
        command.Parameters.AddWithValue("$completedFrom", FormatDate(completedFrom));
        command.Parameters.AddWithValue("$completedTo", FormatDate(completedTo));
        command.Parameters.AddWithValue("$minRank", minRank.HasValue ? minRank.Value : DBNull.Value);
        BindPage(command, limit, offset);

        var results = new List<McpRecordDetail>();
        await using var reader = await command.ExecuteReaderAsync();
        while (await reader.ReadAsync())
        {
            results.Add(new McpRecordDetail(
                reader.GetString(0),
                reader.GetString(1),
                reader.GetString(2),
                reader.IsDBNull(3) ? null : reader.GetString(3),
                reader.IsDBNull(4) ? null : reader.GetString(4),
                reader.GetString(5),
                reader.IsDBNull(6) ? null : DateOnly.Parse(reader.GetString(6), CultureInfo.InvariantCulture),
                reader.IsDBNull(7) ? null : DateOnly.Parse(reader.GetString(7), CultureInfo.InvariantCulture),
                reader.IsDBNull(8) ? null : reader.GetDouble(8),
                reader.IsDBNull(9) ? null : reader.GetInt32(9),
                reader.IsDBNull(10) ? null : reader.GetInt32(10),
                reader.IsDBNull(11) ? null : reader.GetInt32(11),
                reader.IsDBNull(12) ? null : reader.GetInt32(12),
                reader.IsDBNull(13) ? null : reader.GetString(13),
                reader.GetInt32(14)));
        }
        return results;
    }

    public async Task<McpWorkThoughts?> GetWorkThoughtsAsync(string workId, int limit, int offset)
    {
        await using var connection = await OpenAsync();
        var work = await ReadSingleWorkSummaryAsync(connection, workId);
        if (work is null) return null;

        await using var originCommand = connection.CreateCommand();
        originCommand.CommandText = "SELECT origin FROM work_thoughts WHERE work_id = $workId;";
        originCommand.Parameters.AddWithValue("$workId", workId);
        var origin = await originCommand.ExecuteScalarAsync() as string;

        await using var notesCommand = connection.CreateCommand();
        notesCommand.CommandText = """
            SELECT id, work_id, content, location, logged_on, created_at, updated_at
            FROM thought_notes
            WHERE work_id = $workId
            ORDER BY logged_on DESC, created_at DESC, id DESC
            LIMIT $limit OFFSET $offset;
            """;
        notesCommand.Parameters.AddWithValue("$workId", workId);
        BindPage(notesCommand, limit, offset);

        var notes = new List<ThoughtNote>();
        await using var reader = await notesCommand.ExecuteReaderAsync();
        while (await reader.ReadAsync())
        {
            notes.Add(new ThoughtNote
            {
                Id = reader.GetString(0),
                WorkId = reader.GetString(1),
                Content = reader.GetString(2),
                Location = reader.IsDBNull(3) ? null : reader.GetString(3),
                LoggedOn = DateOnly.Parse(reader.GetString(4), CultureInfo.InvariantCulture),
                CreatedAt = DateTimeOffset.Parse(reader.GetString(5), CultureInfo.InvariantCulture),
                UpdatedAt = DateTimeOffset.Parse(reader.GetString(6), CultureInfo.InvariantCulture)
            });
        }
        return new McpWorkThoughts(work, origin, notes);
    }

    public async Task<IReadOnlyList<McpThoughtHit>> SearchThoughtsAsync(
        string? query,
        string? kind,
        DateOnly? loggedFrom,
        DateOnly? loggedTo,
        int limit,
        int offset)
    {
        var hasFilter = !string.IsNullOrEmpty(query) || loggedFrom.HasValue || loggedTo.HasValue;
        await using var connection = await OpenAsync();
        await using var command = connection.CreateCommand();

        if (!hasFilter)
        {
            command.CommandText = """
                SELECT w.id, w.title, w.subtitle, w.author, w.kind,
                       'summary' AS match_type,
                       NULL AS note_id,
                       (SELECT n.logged_on FROM thought_notes n WHERE n.work_id = t.work_id
                        ORDER BY n.logged_on DESC, n.created_at DESC, n.id DESC LIMIT 1) AS logged_on,
                       (SELECT n.location FROM thought_notes n WHERE n.work_id = t.work_id
                        ORDER BY n.logged_on DESC, n.created_at DESC, n.id DESC LIMIT 1) AS location,
                       (SELECT n.content FROM thought_notes n WHERE n.work_id = t.work_id
                        ORDER BY n.logged_on DESC, n.created_at DESC, n.id DESC LIMIT 1) AS content,
                       t.origin,
                       (SELECT COUNT(*) FROM thought_notes n WHERE n.work_id = t.work_id) AS note_count,
                       t.updated_at
                FROM work_thoughts t
                JOIN works w ON w.id = t.work_id
                WHERE ($kind IS NULL OR w.kind = $kind)
                  AND (t.origin IS NOT NULL OR EXISTS (SELECT 1 FROM thought_notes n WHERE n.work_id = t.work_id))
                ORDER BY t.updated_at DESC, w.id
                LIMIT $limit OFFSET $offset;
                """;
        }
        else
        {
            var includeOrigins = !loggedFrom.HasValue && !loggedTo.HasValue && !string.IsNullOrEmpty(query);
            var originUnion = includeOrigins
                ? """
                  UNION ALL
                  SELECT w.id, w.title, w.subtitle, w.author, w.kind,
                         'origin' AS match_type,
                         NULL AS note_id,
                         NULL AS logged_on,
                         NULL AS location,
                         t.origin AS content,
                         NULL AS origin,
                         NULL AS note_count,
                         t.updated_at
                  FROM work_thoughts t
                  JOIN works w ON w.id = t.work_id
                  WHERE t.origin IS NOT NULL
                    AND ($kind IS NULL OR w.kind = $kind)
                    AND (contains_ordinal_ignore_case(t.origin, $query)
                         OR contains_ordinal_ignore_case(w.title, $query)
                         OR contains_ordinal_ignore_case(w.subtitle, $query)
                         OR contains_ordinal_ignore_case(w.author, $query))
                  """
                : string.Empty;

            command.CommandText = $"""
                WITH hits AS (
                    SELECT w.id, w.title, w.subtitle, w.author, w.kind,
                           'note' AS match_type,
                           n.id AS note_id,
                           n.logged_on,
                           n.location,
                           n.content,
                           NULL AS origin,
                           NULL AS note_count,
                           n.updated_at
                    FROM thought_notes n
                    JOIN works w ON w.id = n.work_id
                    WHERE ($kind IS NULL OR w.kind = $kind)
                      AND ($loggedFrom IS NULL OR n.logged_on >= $loggedFrom)
                      AND ($loggedTo IS NULL OR n.logged_on <= $loggedTo)
                      AND ($query IS NULL
                           OR contains_ordinal_ignore_case(n.content, $query)
                           OR contains_ordinal_ignore_case(n.location, $query)
                           OR contains_ordinal_ignore_case(w.title, $query)
                           OR contains_ordinal_ignore_case(w.subtitle, $query)
                           OR contains_ordinal_ignore_case(w.author, $query))
                    {originUnion}
                )
                SELECT id, title, subtitle, author, kind, match_type, note_id, logged_on, location, content, origin, note_count, updated_at
                FROM hits
                ORDER BY COALESCE(logged_on, substr(updated_at, 1, 10)) DESC, updated_at DESC, id, note_id
                LIMIT $limit OFFSET $offset;
                """;
            command.Parameters.AddWithValue("$query", string.IsNullOrEmpty(query) ? DBNull.Value : query);
            command.Parameters.AddWithValue("$loggedFrom", FormatDate(loggedFrom));
            command.Parameters.AddWithValue("$loggedTo", FormatDate(loggedTo));
        }

        command.Parameters.AddWithValue("$kind", (object?)kind ?? DBNull.Value);
        BindPage(command, limit, offset);

        var results = new List<McpThoughtHit>();
        await using var reader = await command.ExecuteReaderAsync();
        while (await reader.ReadAsync())
        {
            results.Add(new McpThoughtHit(
                reader.GetString(0),
                reader.GetString(1),
                reader.IsDBNull(2) ? null : reader.GetString(2),
                reader.IsDBNull(3) ? null : reader.GetString(3),
                reader.GetString(4),
                reader.GetString(5),
                reader.IsDBNull(6) ? null : reader.GetString(6),
                reader.IsDBNull(7) ? null : DateOnly.Parse(reader.GetString(7), CultureInfo.InvariantCulture),
                reader.IsDBNull(8) ? null : reader.GetString(8),
                reader.IsDBNull(9) ? null : reader.GetString(9),
                reader.IsDBNull(10) ? null : reader.GetString(10),
                reader.IsDBNull(11) ? null : reader.GetInt32(11),
                DateTimeOffset.Parse(reader.GetString(12), CultureInfo.InvariantCulture)));
        }
        return results;
    }

    public async Task<bool> RecordExistsAsync(string recordId)
    {
        await using var connection = await OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT EXISTS(SELECT 1 FROM experiences WHERE id = $id);";
        command.Parameters.AddWithValue("$id", recordId);
        return Convert.ToInt32(await command.ExecuteScalarAsync(), CultureInfo.InvariantCulture) == 1;
    }

    private static async Task<McpLibraryCounts> ReadCountsAsync(SqliteConnection connection)
    {
        var statusExpr = WorkStatusSql.ForWork("w.id");
        const string hasCompleted = "EXISTS (SELECT 1 FROM experiences ce WHERE ce.work_id = w.id AND ce.completed_on IS NOT NULL)";
        await using var command = connection.CreateCommand();
        command.CommandText = $$"""
            SELECT
                COUNT(*),
                COALESCE(SUM(CASE WHEN w.kind = 'book' THEN 1 ELSE 0 END), 0),
                COALESCE(SUM(CASE WHEN w.kind = 'screen' THEN 1 ELSE 0 END), 0),
                COALESCE(SUM(CASE WHEN {{hasCompleted}} THEN 1 ELSE 0 END), 0),
                COALESCE(SUM(CASE WHEN w.kind = 'book' AND {{hasCompleted}} THEN 1 ELSE 0 END), 0),
                COALESCE(SUM(CASE WHEN w.kind = 'screen' AND {{hasCompleted}} THEN 1 ELSE 0 END), 0),
                COALESCE(SUM(CASE WHEN {{statusExpr}} = 'in_progress' THEN 1 ELSE 0 END), 0),
                COALESCE(SUM(CASE WHEN {{statusExpr}} = 'planned' THEN 1 ELSE 0 END), 0),
                (SELECT COUNT(*) FROM experiences WHERE completed_on IS NOT NULL),
                (SELECT COUNT(*) FROM work_thoughts t
                 WHERE t.origin IS NOT NULL OR EXISTS (SELECT 1 FROM thought_notes n WHERE n.work_id = t.work_id))
            FROM works w;
            """;
        await using var reader = await command.ExecuteReaderAsync();
        await reader.ReadAsync();
        return new McpLibraryCounts(
            reader.GetInt32(0),
            reader.GetInt32(1),
            reader.GetInt32(2),
            reader.GetInt32(3),
            reader.GetInt32(4),
            reader.GetInt32(5),
            reader.GetInt32(6),
            reader.GetInt32(7),
            reader.GetInt32(8),
            reader.GetInt32(9));
    }

    private static Task<McpWorkSummary[]> ReadTopWorksAsync(SqliteConnection connection, string kind, int limit)
    {
        return ReadWorkSummariesAsync(connection, $$"""
            WITH summaries AS (
                {{SummaryProjection}}
                WHERE w.kind = $kind
                GROUP BY w.id
            )
            SELECT id, title, subtitle, author, kind, status, completed_count, aggregate_rank, latest_activity, tags
            FROM summaries
            WHERE aggregate_rank IS NOT NULL
            ORDER BY aggregate_rank DESC, rated_count DESC, latest_activity DESC, title COLLATE NOCASE, id
            LIMIT $limit;
            """, command =>
        {
            command.Parameters.AddWithValue("$kind", kind);
            command.Parameters.AddWithValue("$limit", limit);
        });
    }

    private static async Task<McpAuthorSummary[]> ReadTopAuthorsAsync(SqliteConnection connection, int limit)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = $$"""
            WITH rated_works AS (
                SELECT w.id AS work_id, TRIM(w.author) AS author,
                       COUNT(*) AS rating_count,
                       {{WorkSummarySql.AverageRank}} AS work_rank
                FROM experiences e
                JOIN works w ON w.id = e.work_id
                WHERE w.kind = 'book' AND TRIM(COALESCE(w.author, '')) <> ''
                  AND {{WorkSummarySql.HasCompletedRating}}
                GROUP BY w.id, TRIM(w.author)
            )
            SELECT author, COUNT(*) AS work_count, SUM(rating_count) AS rating_count,
                   AVG(work_rank) AS author_rank
            FROM rated_works
            GROUP BY author
            ORDER BY author_rank DESC, rating_count DESC, author
            LIMIT $limit;
            """;
        command.Parameters.AddWithValue("$limit", limit);
        var authors = new List<McpAuthorSummary>();
        await using var reader = await command.ExecuteReaderAsync();
        while (await reader.ReadAsync())
        {
            authors.Add(new McpAuthorSummary(
                reader.GetString(0),
                reader.GetInt32(1),
                reader.GetInt32(2),
                Math.Round(reader.GetDouble(3) * DashboardAuthorRank.ScoreMaximum / RatingScale.RankMaximum,
                    1, MidpointRounding.AwayFromZero)));
        }
        return [.. authors];
    }

    private static async Task<McpWorkSummary?> ReadSingleWorkSummaryAsync(SqliteConnection connection, string workId)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = $$"""
            WITH summaries AS (
                {{SummaryProjection}}
                WHERE w.id = $id
                GROUP BY w.id
            )
            SELECT id, title, subtitle, author, kind, status, completed_count, aggregate_rank, latest_activity, tags
            FROM summaries;
            """;
        command.Parameters.AddWithValue("$id", workId);
        await using var reader = await command.ExecuteReaderAsync();
        return await reader.ReadAsync() ? ReadWorkSummary(reader) : null;
    }

    private static async Task<McpWorkSummary[]> ReadWorkSummariesAsync(
        SqliteConnection connection,
        string sql,
        Action<SqliteCommand>? bind = null)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        bind?.Invoke(command);
        var results = new List<McpWorkSummary>();
        await using var reader = await command.ExecuteReaderAsync();
        while (await reader.ReadAsync())
        {
            results.Add(ReadWorkSummary(reader));
        }
        return [.. results];
    }

    private static McpWorkSummary ReadWorkSummary(SqliteDataReader reader) => new(
        reader.GetString(0),
        reader.GetString(1),
        reader.IsDBNull(2) ? null : reader.GetString(2),
        reader.IsDBNull(3) ? null : reader.GetString(3),
        reader.GetString(4),
        reader.GetString(5),
        reader.GetInt32(6),
        reader.IsDBNull(7) ? null : reader.GetDouble(7),
        reader.IsDBNull(8) ? null : DateOnly.Parse(reader.GetString(8), CultureInfo.InvariantCulture),
        reader.IsDBNull(9) ? [] : JsonSerializer.Deserialize<string[]>(reader.GetString(9)) ?? []);

    private static object FormatDate(DateOnly? value) =>
        value.HasValue ? value.Value.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) : DBNull.Value;
}
