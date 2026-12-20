using System.Globalization;
using System.IO;
using System.Text.Json;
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
               w.author,
               (SELECT json_group_array(json_object('Id', id, 'Name', name, 'Kind', kind, 'Seal', seal, 'ParentId', parent_id))
                FROM ({{WorkSummarySql.OrderedTags}})) AS tags
        FROM works w
        LEFT JOIN experiences e ON e.work_id = w.id
        """;

    public async Task<IReadOnlyList<MediaWork>> GetWorksAsync()
    {
        var works = new List<MediaWork>();
        await using var connection = await OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = WorkSelect + "\n" + $$"""
            GROUP BY w.id
            ORDER BY {{WorkOrdering.RecentSql("w")}};
            """;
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
        await using var command = connection.CreateCommand();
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
        await using var command = connection.CreateCommand();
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
        await using var transaction = connection.BeginTransaction();

        // The composite foreign keys require detaching old-kind links before changing works.kind.
        var migratedTags = new List<(string Name, string Key)>();
        await using (var tags = connection.CreateCommand())
        {
            tags.Transaction = transaction;
            tags.CommandText = $$"""
                SELECT t.name, t.normalized_name
                FROM work_tags wt JOIN tags t ON t.id = wt.tag_id
                LEFT JOIN tags p ON p.id = t.parent_id
                WHERE wt.work_id = $id AND wt.kind <> $kind
                ORDER BY {{WorkSummarySql.TagOrder}};
                """;
            tags.Parameters.AddWithValue("$id", work.Id);
            tags.Parameters.AddWithValue("$kind", work.Kind);
            await using (var reader = await tags.ExecuteReaderAsync())
            {
                while (await reader.ReadAsync())
                    migratedTags.Add((reader.GetString(0), reader.GetString(1)));
            }
            if (migratedTags.Count > 0)
            {
                tags.CommandText = "DELETE FROM work_tags WHERE work_id = $id AND kind <> $kind;";
                await tags.ExecuteNonQueryAsync();
            }
        }

        await using (var command = connection.CreateCommand())
        {
            command.Transaction = transaction;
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
            if (await command.ExecuteNonQueryAsync() != 1)
                throw new InvalidOperationException("这部作品已不存在，无法保存修改。");
        }

        foreach (var (name, key) in migratedTags)
            await TagRepository.AttachInTransactionAsync(connection, transaction, work.Id, work.Kind, name, key);

        await transaction.CommitAsync();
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
            LatestActivityOn = reader.IsDBNull(12) ? null : DateOnly.Parse(reader.GetString(12), CultureInfo.InvariantCulture),
            Tags = JsonSerializer.Deserialize<WorkTag[]>(reader.GetString(15)) ?? []
        };
    }

    private const string Deleting = ".deleting-";

    internal async Task RestoreInterruptedDeletesAsync()
    {
        var staged = from dir in new DirectoryInfo(Database.CoversDirectory).EnumerateDirectories("*" + Deleting + "*")
                     let marker = dir.Name.LastIndexOf(Deleting, StringComparison.Ordinal)
                     where marker > 0 && !dir.Attributes.HasFlag(FileAttributes.ReparsePoint)
                         && Guid.TryParseExact(dir.Name.AsSpan(marker + Deleting.Length), "N", out _)
                     select (WorkId: dir.Name[..marker], Directory: dir);
        foreach (var group in staged.GroupBy(entry => entry.WorkId, StringComparer.OrdinalIgnoreCase))
        {
            // Never guess between conflicting copies or remove files from an unrecognized directory.
            if (group.Count() != 1 || group.Key is "." or ".." || string.IsNullOrWhiteSpace(group.Key)) continue;
            var directory = Database.GetCoverDirectory(group.Key);
            using var coverLock = await CoverDirectoryLock.AcquireAsync(directory);
            var candidate = group.Single().Directory;
            if (Directory.Exists(directory) || File.Exists(directory) || !Directory.Exists(candidate.FullName)) continue;
            await using var connection = await OpenAsync();
            await using var check = connection.CreateCommand();
            check.CommandText = "SELECT 1 FROM works WHERE id=$work AND NOT EXISTS (SELECT 1 FROM works WHERE id=$staged);";
            check.Parameters.AddWithValue("$work", group.Key);
            check.Parameters.AddWithValue("$staged", candidate.Name);
            if (await check.ExecuteScalarAsync() is not null)
                Directory.Move(candidate.FullName, directory);
        }
    }

    public async Task DeleteWorkAsync(string workId)
    {
        var coverDirectory = Database.GetCoverDirectory(workId);
        using var coverLock = await CoverDirectoryLock.AcquireAsync(coverDirectory);
        var temporaryDirectory = coverDirectory + Deleting + Guid.NewGuid().ToString("N");
        if (Directory.Exists(coverDirectory))
        {
            Directory.Move(coverDirectory, temporaryDirectory);
        }
        try
        {
            await using var connection = await OpenAsync();
            await using var command = connection.CreateCommand();
            command.CommandText = "DELETE FROM works WHERE id=$id;";
            command.Parameters.AddWithValue("$id", workId);
            if (await command.ExecuteNonQueryAsync() != 1)
                throw new InvalidOperationException("这部作品已不存在，无法删除。");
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
