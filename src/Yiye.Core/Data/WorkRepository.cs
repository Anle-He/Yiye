using System.Globalization;
using System.IO;
using Microsoft.Data.Sqlite;
using Yiye.Models;

namespace Yiye.Data;

public sealed class WorkRepository(Database database) : SqliteStore(database)
{
    private static readonly string WorkSelect = $$"""
        SELECT w.id, w.title, w.subtitle, w.kind,
               {{WorkStatusSql.ForWork("w.id")}} AS status,
               w.total_episodes, w.created_at, w.updated_at,
               COUNT(e.completed_on) AS experience_count,
               SUM(CASE WHEN e.started_on IS NOT NULL AND e.completed_on IS NULL THEN 1 ELSE 0 END) AS active_count,
               {{WorkSummarySql.RatedCount}} AS rated_count,
               {{WorkSummarySql.DisplayedRank}} AS aggregate_rank,
               MAX(e.completed_on) AS latest_activity,
               {{WorkSummarySql.PrimaryCover}} AS primary_cover_file,
               w.author
        FROM works w
        LEFT JOIN experiences e ON e.work_id = w.id
        """;

    private const string WorkOrder = """
            GROUP BY w.id
            ORDER BY COALESCE(latest_activity, substr(w.created_at, 1, 10)) DESC, w.created_at DESC, w.id;
            """;

    public Task<IReadOnlyList<MediaWork>> GetWorksAsync() => ReadWorksAsync(WorkSelect + "\n" + WorkOrder);

    public Task<IReadOnlyList<MediaWork>> SearchWorksAsync(string? query, string? kind, int limit, int offset)
    {
        // Select the page before joining experiences for scores or looking up cover files.
        const string pageSql = """
            WITH page AS (
                SELECT w.id FROM works w
                WHERE ($kind IS NULL OR w.kind = $kind)
                  AND ($query IS NULL OR contains_ordinal_ignore_case(w.title, $query)
                       OR contains_ordinal_ignore_case(w.subtitle, $query)
                       OR contains_ordinal_ignore_case(w.author, $query))
                ORDER BY COALESCE((SELECT MAX(e.completed_on) FROM experiences e WHERE e.work_id = w.id),
                                  substr(w.created_at, 1, 10)) DESC, w.created_at DESC, w.id
                LIMIT $limit OFFSET $offset
            )
            """;
        return ReadWorksAsync(pageSql + "\n" + WorkSelect + "\nWHERE w.id IN (SELECT id FROM page)\n" + WorkOrder, command =>
        {
            command.Parameters.AddWithValue("$query", string.IsNullOrEmpty(query) ? DBNull.Value : query);
            command.Parameters.AddWithValue("$kind", (object?)kind ?? DBNull.Value);
            BindPage(command, limit, offset);
        });
    }

    private async Task<IReadOnlyList<MediaWork>> ReadWorksAsync(string sql, Action<SqliteCommand>? bind = null)
    {
        var works = new List<MediaWork>();
        await using var connection = await OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        bind?.Invoke(command);
        await using var reader = await command.ExecuteReaderAsync();
        while (await reader.ReadAsync())
        {
            works.Add(ReadWork(reader));
        }
        return works;
    }

    public async Task<MediaWork?> GetWorkAsync(string id)
    {
        await using var connection = await OpenAsync();
        var command = connection.CreateCommand();
        command.CommandText = WorkSelect + "\n" + """
            WHERE w.id = $id
            GROUP BY w.id;
            """;
        command.Parameters.AddWithValue("$id", id);
        await using var reader = await command.ExecuteReaderAsync();
        return await reader.ReadAsync() ? ReadWork(reader) : null;
    }

    public async Task AddWorkAsync(MediaWork work)
    {
        await using var connection = await OpenAsync();
        var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO works (id, title, subtitle, author, kind, status, total_episodes, created_at, updated_at)
            VALUES ($id, $title, $subtitle, $author, $kind, $status, $totalEpisodes, $createdAt, $updatedAt);
            """;
        command.Parameters.AddWithValue("$id", work.Id);
        command.Parameters.AddWithValue("$title", work.Title);
        command.Parameters.AddWithValue("$subtitle", (object?)work.Subtitle ?? DBNull.Value);
        command.Parameters.AddWithValue("$author", work.Kind == "book" ? (object?)work.Author ?? DBNull.Value : DBNull.Value);
        command.Parameters.AddWithValue("$kind", work.Kind);
        command.Parameters.AddWithValue("$status", (object?)work.Status ?? DBNull.Value);
        command.Parameters.AddWithValue("$totalEpisodes", work.TotalEpisodes ?? (object)DBNull.Value);
        command.Parameters.AddWithValue("$createdAt", work.CreatedAt.ToString("O"));
        command.Parameters.AddWithValue("$updatedAt", work.UpdatedAt.ToString("O"));
        await command.ExecuteNonQueryAsync();
    }

    public async Task UpdateWorkMetadataAsync(MediaWork work)
    {
        await using var connection = await OpenAsync();
        var command = connection.CreateCommand();
        command.CommandText = """
            UPDATE works
            SET title = $title, subtitle = $subtitle, author = $author, kind = $kind, updated_at = $updatedAt
            WHERE id = $id;
            """;
        command.Parameters.AddWithValue("$id", work.Id);
        command.Parameters.AddWithValue("$title", work.Title);
        command.Parameters.AddWithValue("$subtitle", (object?)work.Subtitle ?? DBNull.Value);
        command.Parameters.AddWithValue("$author", work.Kind == "book" ? (object?)work.Author ?? DBNull.Value : DBNull.Value);
        command.Parameters.AddWithValue("$kind", work.Kind);
        command.Parameters.AddWithValue("$updatedAt", work.UpdatedAt.ToString("O"));
        await command.ExecuteNonQueryAsync();
    }

    private MediaWork ReadWork(SqliteDataReader reader)
    {
        var primaryCoverPath = ReadCoverPath(reader, 0, 13);
        return new MediaWork
        {
            Id = reader.GetString(0),
            Title = reader.GetString(1),
            Subtitle = reader.IsDBNull(2) ? null : reader.GetString(2),
            Author = reader.IsDBNull(14) ? null : reader.GetString(14),
            Kind = reader.GetString(3),
            Status = reader.IsDBNull(4) ? null : reader.GetString(4),
            TotalEpisodes = reader.IsDBNull(5) ? null : reader.GetInt32(5),
            PrimaryCoverPath = primaryCoverPath,
            CreatedAt = DateTimeOffset.Parse(reader.GetString(6), CultureInfo.InvariantCulture),
            UpdatedAt = DateTimeOffset.Parse(reader.GetString(7), CultureInfo.InvariantCulture),
            ExperienceCount = reader.GetInt32(8),
            HasActiveExperience = reader.GetInt32(9) > 0,
            RatedExperienceCount = reader.GetInt32(10),
            AggregateRank = reader.IsDBNull(11) ? null : reader.GetDouble(11),
            LatestActivityOn = reader.IsDBNull(12) ? null : DateOnly.Parse(reader.GetString(12), CultureInfo.InvariantCulture)
        };
    }

    public async Task DeleteWorkAsync(string workId)
    {
        var coverDirectory = Database.GetCoverDirectory(workId);
        using var coverLock = await CoverDirectoryLock.AcquireAsync(coverDirectory);
        var temporaryDirectory = coverDirectory + ".deleting-" + Guid.NewGuid().ToString("N");
        if (Directory.Exists(coverDirectory))
        {
            Directory.Move(coverDirectory, temporaryDirectory);
        }
        try
        {
            await using var connection = await OpenAsync();
            var command = connection.CreateCommand();
            command.CommandText = "DELETE FROM works WHERE id=$id;";
            command.Parameters.AddWithValue("$id", workId);
            await command.ExecuteNonQueryAsync();
        }
        catch
        {
            if (Directory.Exists(temporaryDirectory))
            {
                Directory.Move(temporaryDirectory, coverDirectory);
            }
            throw;
        }
        try
        {
            if (Directory.Exists(temporaryDirectory))
            {
                Directory.Delete(temporaryDirectory, recursive: true);
            }
        }
        catch (IOException)
        {
            // The database deletion has committed; leftover covers must not prevent the UI refresh.
        }
        catch (UnauthorizedAccessException)
        {
            // The database deletion has committed; leftover covers must not prevent the UI refresh.
        }
    }
}
