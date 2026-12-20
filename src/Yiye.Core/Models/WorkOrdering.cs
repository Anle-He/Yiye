namespace Yiye.Models;

/// <summary>Ordering shared by the desktop catalog and SQLite queries.</summary>
public static class WorkOrdering
{
    public static IComparer<MediaWork> Recent { get; } = Comparer<MediaWork>.Create((a, b) =>
    {
        var dateA = a.LatestActivityOn ?? DateOnly.FromDateTime(a.CreatedAt.Date);
        var dateB = b.LatestActivityOn ?? DateOnly.FromDateTime(b.CreatedAt.Date);
        var result = dateB.CompareTo(dateA);
        if (result != 0) return result;
        result = string.CompareOrdinal(b.CreatedAt.ToString("O"), a.CreatedAt.ToString("O"));
        return result != 0 ? result : string.CompareOrdinal(a.Id, b.Id);
    });

    internal static string RecentSql(string tableAlias = "")
    {
        var prefix = string.IsNullOrEmpty(tableAlias) ? string.Empty : $"{tableAlias}.";
        return $"COALESCE(latest_activity, substr({prefix}created_at, 1, 10)) DESC, {prefix}created_at DESC, {prefix}id";
    }

    public static IOrderedEnumerable<MediaWork> ByRating(IEnumerable<MediaWork> works) => works
        .OrderByDescending(work => work.AggregateRank)
        .ThenByDescending(work => work.RatedExperienceCount)
        .ThenByDescending(work => work.LatestActivityOn)
        .ThenByDescending(work => work.CreatedAt.ToString("O"), StringComparer.Ordinal)
        .ThenBy(work => work.Title, StringComparer.Ordinal)
        .ThenBy(work => work.Id, StringComparer.Ordinal);

    internal const string RatingTies = "w.created_at DESC, w.title COLLATE yiye_ordinal, w.id";
    internal const string RatingSql = "aggregate_rank DESC, rated_count DESC, latest_activity DESC, " + RatingTies;
}
