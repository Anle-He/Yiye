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

    // A work linked to several children (or also to their parent) counts once in the parent.
    public const string TagMemberships = """
        SELECT work_id, tag_id FROM work_tags
        UNION
        SELECT wt.work_id, t.parent_id FROM work_tags wt JOIN tags t ON t.id = wt.tag_id
        WHERE t.parent_id IS NOT NULL
        """;
    public const string TagOrder = "t.kind, COALESCE(p.sort_order, t.sort_order), t.parent_id IS NOT NULL, t.sort_order, t.id";

    // Project only explicit links on the work itself.
    public const string OrderedTags = $$"""
        SELECT t.*
        FROM work_tags wt JOIN tags t ON t.id = wt.tag_id
        LEFT JOIN tags p ON p.id = t.parent_id
        WHERE wt.work_id = w.id
        ORDER BY {{TagOrder}}
        """;
    public const string PrimaryCover = """
        (SELECT c.file_name FROM work_covers c WHERE c.work_id = w.id
         ORDER BY c.sort_order, c.created_at LIMIT 1)
        """;
}
