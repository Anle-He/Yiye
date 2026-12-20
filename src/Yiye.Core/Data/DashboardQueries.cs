using System.Globalization;
using Microsoft.Data.Sqlite;
using Yiye.Models;

namespace Yiye.Data;

public sealed class DashboardQueries(Database database) : SqliteStore(database)
{
    public async Task<DashboardShowcase> GetDashboardShowcaseAsync(int authorLimit = 8)
    {
        var works = new List<DashboardShowcaseItem>();
        await using var connection = await OpenAsync();

        await using var worksCommand = connection.CreateCommand();
        worksCommand.CommandText = $$"""
            SELECT w.id, w.title, w.kind, w.author,
                   COUNT(e.id) AS completion_count,
                   {{WorkSummarySql.RatedCount}} AS rating_count,
                   {{WorkSummarySql.DisplayedRank}} AS aggregate_rank,
                   MIN(e.completed_on) AS first_completed_on,
                   MAX(e.completed_on) AS latest_completed_on,
                   {{WorkSummarySql.PrimaryCover}} AS primary_cover_file
            FROM works w
            JOIN experiences e ON e.work_id = w.id AND e.completed_on IS NOT NULL
            GROUP BY w.id
            ORDER BY latest_completed_on DESC, {{WorkOrdering.RatingTies}};
            """;
        await using (var reader = await worksCommand.ExecuteReaderAsync())
        {
            while (await reader.ReadAsync())
            {
                var primaryCoverPath = ReadCoverPath(reader, 0, 9);
                works.Add(new DashboardShowcaseItem
                {
                    WorkId = reader.GetString(0),
                    Title = reader.GetString(1),
                    Kind = reader.GetString(2),
                    Author = reader.IsDBNull(3) ? null : reader.GetString(3),
                    CompletionCount = reader.GetInt32(4),
                    RatingCount = reader.GetInt32(5),
                    AggregateRank = reader.IsDBNull(6) ? null : reader.GetDouble(6),
                    FirstCompletedOn = DateOnly.Parse(reader.GetString(7), CultureInfo.InvariantCulture),
                    LatestCompletedOn = DateOnly.Parse(reader.GetString(8), CultureInfo.InvariantCulture),
                    PrimaryCoverPath = primaryCoverPath
                });
            }
        }

        return new DashboardShowcase
        {
            CompletedWorks = works,
            TopAuthors = await ReadTopAuthorsAsync(connection, authorLimit)
        };
    }

    internal static async Task<IReadOnlyList<DashboardAuthorRank>> ReadTopAuthorsAsync(SqliteConnection connection, int authorLimit)
    {
        var authors = new List<DashboardAuthorRank>();
        await using var authorsCommand = connection.CreateCommand();
        authorsCommand.CommandText = $$"""
            WITH rated_works AS (
                SELECT TRIM(w.author) AS author,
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
            LIMIT $authorLimit;
            """;
        authorsCommand.Parameters.AddWithValue("$authorLimit", Math.Clamp(authorLimit, 1, 20));
        await using (var reader = await authorsCommand.ExecuteReaderAsync())
        {
            var position = 1;
            while (await reader.ReadAsync())
            {
                authors.Add(new DashboardAuthorRank
                {
                    Position = position++,
                    Author = reader.GetString(0),
                    WorkCount = reader.GetInt32(1),
                    RatingCount = reader.GetInt32(2),
                    Score = Math.Round(reader.GetDouble(3) * DashboardAuthorRank.ScoreMaximum / RatingScale.RankMaximum,
                        1, MidpointRounding.AwayFromZero)
                });
            }
        }

        return authors;
    }
}
