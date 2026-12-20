using System.Globalization;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using Yiye.Models;

namespace Yiye.Data;

public sealed class McpLibraryQueries(Database database) : SqliteStore(database)
{
    private static readonly string SummaryProjection = $$"""
        SELECT w.id, w.title, w.subtitle, w.author, w.kind,
               {{WorkStatusSql.ForWork("w.id")}} AS status,
               COUNT(e.completed_on) AS completed_count,
               {{WorkSummarySql.RatedCount}} AS rated_count,
               {{WorkSummarySql.DisplayedRank}} AS aggregate_rank,
               MAX(e.completed_on) AS latest_activity,
               w.created_at
        FROM works w
        LEFT JOIN experiences e ON e.work_id = w.id
        """;

    // Column order matches ReadWorkSummary. Fetch tag names only for the selected rows.
    private const string ReadSummaryColumns = $$"""
        SELECT w.id, w.title, w.subtitle, w.author, w.kind, w.status, w.completed_count,
               w.aggregate_rank, w.latest_activity,
               (SELECT json_group_array(name) FROM ({{WorkSummarySql.OrderedTags}})) AS tags
        FROM summaries w
        """;

    // The read-only server may start before the desktop upgrades a v5 or v6 library.
    private static async Task<string> WithTagsAsync(SqliteConnection connection)
    {
        if (await DatabaseMigrator.GetSchemaVersionAsync(connection) >= 7) return "WITH ";
        connection.CreateFunction<string, string>("tag_path", WorkTag.NormalizeName, isDeterministic: true);
        return """
            WITH tags AS (
                SELECT id, kind, name, tag_path(normalized_name) AS normalized_name,
                       NULL AS parent_id, normalized_name AS sort_order
                FROM main.tags
            ),
            """;
    }

    public async Task<McpLibraryOverview> GetOverviewAsync(int authorLimit = 8, int topWorksLimit = 5)
    {
        var clampedWorks = Math.Clamp(topWorksLimit, 1, 20);
        await using var connection = await OpenAsync();
        // CreateCommand inherits the transaction, so a desktop save cannot split the overview.
        using var snapshot = connection.BeginTransaction(deferred: true);

        var counts = await ReadCountsAsync(connection);
        var inProgress = await ReadWorkSummariesAsync(connection, $$"""
            summaries AS (
                {{SummaryProjection}}
                GROUP BY w.id
            )
            {{ReadSummaryColumns}}
            WHERE status = 'in_progress'
            ORDER BY {{WorkOrdering.RecentSql()}}
            LIMIT 20;
            """);

        var topBooks = await ReadTopWorksAsync(connection, "book", clampedWorks);
        var topScreens = await ReadTopWorksAsync(connection, "screen", clampedWorks);
        var authors = await DashboardQueries.ReadTopAuthorsAsync(connection, authorLimit);
        var topAuthors = authors.Select(author => new McpAuthorSummary(
            author.Author, author.WorkCount, author.RatingCount, author.Score)).ToArray();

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
            "rating" => WorkOrdering.RatingSql,
            "title" => "title COLLATE NOCASE ASC, id",
            _ => WorkOrdering.RecentSql()
        };
        var tagKey = string.IsNullOrWhiteSpace(tag) ? null : WorkTag.NormalizeName(tag).ToLowerInvariant();

        await using var connection = await OpenAsync();
        return await ReadWorkSummariesAsync(connection, $$"""
            summaries AS (
                {{SummaryProjection}}
                WHERE ($kind IS NULL OR w.kind = $kind)
                  AND ($status IS NULL OR {{WorkStatusSql.ForWork("w.id")}} = $status)
                  AND ($tag IS NULL
                       OR EXISTS (
                           SELECT 1 FROM work_tags wt
                           JOIN tags t ON t.id = wt.tag_id
                           LEFT JOIN tags p ON p.id = t.parent_id
                           WHERE wt.work_id = w.id AND (t.normalized_name = $tag OR p.normalized_name = $tag)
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
            {{ReadSummaryColumns}}
            WHERE ($minRank IS NULL OR aggregate_rank >= $minRank)
            ORDER BY {{orderBy}}
            LIMIT $limit OFFSET $offset;
            """, command =>
        {
            command.Parameters.AddWithValue("$query", string.IsNullOrEmpty(query) ? DBNull.Value : query);
            command.Parameters.AddWithValue("$kind", (object?)kind ?? DBNull.Value);
            command.Parameters.AddWithValue("$status", (object?)status ?? DBNull.Value);
            command.Parameters.AddWithValue("$tag", (object?)tagKey ?? DBNull.Value);
            command.Parameters.AddWithValue("$completedFrom", FormatDate(completedFrom));
            command.Parameters.AddWithValue("$completedTo", FormatDate(completedTo));
            command.Parameters.AddWithValue("$minRank", minRank.HasValue ? minRank.Value : DBNull.Value);
            BindPage(command, limit, offset);
        });
    }

    public async Task<IReadOnlyList<McpTagSummary>> ListTagsAsync(string? kind, int limit, int offset)
    {
        await using var connection = await OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = await WithTagsAsync(connection) + $$"""
            work_ranks AS (
                SELECT w.id AS work_id, {{WorkSummarySql.DisplayedTenths}} AS rank_tenths
                FROM works w
                LEFT JOIN experiences e ON e.work_id = w.id
                GROUP BY w.id
            )
            SELECT t.id, t.name, t.kind,
                   COUNT(wt.work_id) AS work_count,
                   {{WorkSummarySql.RoundedMean("wr.rank_tenths")}} / 10.0 AS avg_rank
            FROM tags t
            LEFT JOIN tags p ON p.id = t.parent_id
            LEFT JOIN ({{WorkSummarySql.TagMemberships}}) wt ON wt.tag_id = t.id
            LEFT JOIN work_ranks wr ON wr.work_id = wt.work_id
            WHERE ($kind IS NULL OR t.kind = $kind)
            GROUP BY t.id
            ORDER BY {{WorkSummarySql.TagOrder}}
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

    public async Task<(McpWorkSummary Work, IReadOnlyList<MediaExperience> Records)?> GetWorkRecordsAsync(
        string workId, int limit, int offset)
    {
        await using var connection = await OpenAsync();
        using var snapshot = connection.BeginTransaction(deferred: true);
        var work = await ReadSingleWorkSummaryAsync(connection, workId);
        if (work is null) return null;
        return (work, await ExperienceRepository.ReadExperiencesAsync(connection, workId, limit, offset));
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
        command.CommandText = $$"""
            SELECT e.id, w.id, w.title, w.subtitle, w.author, w.kind,
                   e.started_on, e.completed_on,
                   {{WorkSummarySql.Rank}} AS rank,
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
                   AND {{WorkSummarySql.Rank}} >= $minRank))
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
        using var snapshot = connection.BeginTransaction(deferred: true);
        var work = await ReadSingleWorkSummaryAsync(connection, workId);
        if (work is null) return null;

        var (origin, notes) = await ThoughtsRepository.ReadThreadAsync(connection, workId, newestFirst: true, limit, offset);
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
            command.CommandText = $$"""
                SELECT w.id, w.title, w.subtitle, w.author, w.kind,
                       'summary' AS match_type, NULL AS note_id,
                       t.logged_on, t.location, t.content, t.origin, t.note_count, t.updated_at
                FROM ({{ThoughtsRepository.SummarySelect}}) t
                JOIN works w ON w.id = t.work_id
                WHERE ($kind IS NULL OR w.kind = $kind)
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

    public async Task<IReadOnlyList<HistoricalProgressEntry>?> GetRecordProgressAsync(string recordId, int limit, int offset)
    {
        await using var connection = await OpenAsync();
        using var snapshot = connection.BeginTransaction(deferred: true);
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT 1 FROM experiences WHERE id = $id;";
        command.Parameters.AddWithValue("$id", recordId);
        if (await command.ExecuteScalarAsync() is null) return null;
        return await ExperienceRepository.ReadHistoricalProgressAsync(connection, recordId, limit, offset);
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
            summaries AS (
                {{SummaryProjection}}
                WHERE w.kind = $kind
                GROUP BY w.id
            )
            {{ReadSummaryColumns}}
            WHERE aggregate_rank IS NOT NULL
            ORDER BY {{WorkOrdering.RatingSql}}
            LIMIT $limit;
            """, command =>
        {
            command.Parameters.AddWithValue("$kind", kind);
            command.Parameters.AddWithValue("$limit", limit);
        });
    }

    private static async Task<McpWorkSummary?> ReadSingleWorkSummaryAsync(SqliteConnection connection, string workId)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = await WithTagsAsync(connection) + $$"""
            summaries AS (
                {{SummaryProjection}}
                WHERE w.id = $id
                GROUP BY w.id
            )
            {{ReadSummaryColumns}};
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
        command.CommandText = await WithTagsAsync(connection) + sql;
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
