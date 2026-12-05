namespace Yiye.Data;

internal static class WorkSummarySql
{
    public const string Rank = "calculate_rank(e.allure, e.immersion, e.rationality, e.illumination)";
    public const string HasCompletedRating = """
        e.completed_on IS NOT NULL AND e.allure IS NOT NULL AND e.immersion IS NOT NULL
        AND e.rationality IS NOT NULL AND e.illumination IS NOT NULL
        """;
    public const string RatedCount = "SUM(CASE WHEN " + HasCompletedRating + " THEN 1 ELSE 0 END)";
    public const string AverageRank = "AVG(CASE WHEN e.completed_on IS NOT NULL THEN " + Rank + " END)";
    public const string DisplayedRank = "ROUND(" + AverageRank + ", 1)";
    public const string PrimaryCover = """
        (SELECT c.file_name FROM work_covers c WHERE c.work_id = w.id
         ORDER BY c.sort_order, c.created_at LIMIT 1)
        """;
}
