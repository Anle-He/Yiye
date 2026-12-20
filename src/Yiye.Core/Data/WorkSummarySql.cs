namespace Yiye.Data;

internal static class WorkSummarySql
{
    private const string Tenths = "rank_tenths(e.allure, e.immersion, e.rationality, e.illumination)";
    public const string Rank = Tenths + " / 10.0";
    public const string HasCompletedRating = """
        e.completed_on IS NOT NULL AND e.allure IS NOT NULL AND e.immersion IS NOT NULL
        AND e.rationality IS NOT NULL AND e.illumination IS NOT NULL
        """;
    private const string CompletedTenths = "CASE WHEN e.completed_on IS NOT NULL THEN " + Tenths + " END";
    public const string RatedCount = "COUNT(" + CompletedTenths + ")";
    public const string AverageRank = "AVG(" + CompletedTenths + ") / 10.0";
    public static readonly string DisplayedTenths = RoundedMean(CompletedTenths);
    public static readonly string DisplayedRank = DisplayedTenths + " / 10.0";

    // Integer division rounds positive midpoints up without a floating-point average.
    public static string RoundedMean(string tenths) =>
        $"(SUM({tenths}) + COUNT({tenths}) / 2) / COUNT({tenths})";

    // Both projections build their own JSON shape over this ordered tag set.
    public const string OrderedTags = """
        SELECT t.id, t.name, t.kind
        FROM work_tags wt JOIN tags t ON t.id = wt.tag_id
        WHERE wt.work_id = w.id
        ORDER BY t.normalized_name
        """;
    public const string PrimaryCover = """
        (SELECT c.file_name FROM work_covers c WHERE c.work_id = w.id
         ORDER BY c.sort_order, c.created_at LIMIT 1)
        """;
}
