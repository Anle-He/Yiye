namespace Yiye.Models;

/// <summary>Single source of truth for recent work ordering shared by SQL queries and in-memory catalog updates.</summary>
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
}
