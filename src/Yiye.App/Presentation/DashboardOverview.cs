using Yiye.Models;

namespace Yiye.Presentation;

/// <summary>All dashboard sections describe the same set of completed works.</summary>
public sealed record DashboardOverview(int BookCount, int ScreenCount)
{
    public int CompletedWorkCount => BookCount + ScreenCount;
    public double BookShare => CompletedWorkCount == 0 ? 0 : (double)BookCount / CompletedWorkCount;
    public double ScreenShare => CompletedWorkCount == 0 ? 0 : (double)ScreenCount / CompletedWorkCount;
    public IReadOnlyList<ShowcaseCard> RecentWorks { get; private init; } = [];
    public IReadOnlyList<ShowcaseRank> BookRanks { get; private init; } = [];
    public IReadOnlyList<ShowcaseRank> ScreenRanks { get; private init; } = [];
    public IEnumerable<ShowcaseCard> TopBooks => BookRanks.SelectMany(rank => rank.Works);
    public IEnumerable<ShowcaseCard> TopScreens => ScreenRanks.SelectMany(rank => rank.Works);
    public IReadOnlyList<AuthorCard> TopAuthors { get; private init; } = [];

    public static DashboardOverview FromCompletedWorks(
        IEnumerable<DashboardShowcaseItem> works, IEnumerable<DashboardAuthorRank>? authors = null)
    {
        var completed = works.Where(work => work.CompletionCount > 0).DistinctBy(work => work.WorkId).ToArray();
        var recent = completed.OrderByDescending(work => work.LatestCompletedOn)
            .ThenBy(work => work.Title, StringComparer.Ordinal)
            .ThenBy(work => work.WorkId, StringComparer.Ordinal)
            .Take(6).ToArray();
        return new(completed.Count(work => work.Kind == "book"), completed.Count(work => work.Kind == "screen"))
        {
            RecentWorks = recent.Select((item, index) => new ShowcaseCard(item, index + 1, isLast: index == recent.Length - 1)).ToArray(),
            BookRanks = TopRated(completed, "book"),
            ScreenRanks = TopRated(completed, "screen"),
            TopAuthors = AuthorCard.CreateShelf(authors ?? [])
        };
    }

    // AggregateRank is already the displayed one-decimal score. Only order ties within a rank.
    private static ShowcaseRank[] TopRated(IEnumerable<DashboardShowcaseItem> works, string kind)
    {
        var groups = works.Where(item => item.Kind == kind && item.AggregateRank is not null)
            .GroupBy(item => item.AggregateRank!.Value)
            .OrderByDescending(group => group.Key)
            .Take(3)
            .ToArray();
        var authors = AuthorCard.CompactNames(groups.SelectMany(group => group).Select(item => item.Author).OfType<string>());
        return groups.Select((group, index) => new ShowcaseRank(index + 1, kind, group.Key, group
                .OrderByDescending(item => item.RatingCount)
                .ThenByDescending(item => item.LatestCompletedOn)
                .Select(item => new ShowcaseCard(item, index + 1)
                {
                    RankAuthor = item.Author is null ? null : authors[item.Author]
                })
                .ToArray()))
            .ToArray();
    }
}

public sealed record ShowcaseRank(int Position, string Kind, double Score, IReadOnlyList<ShowcaseCard> Works)
{
    public bool IsTie => Works.Count > 1;
    public string PositionLabel => Position switch { 1 => "壹", 2 => "贰", 3 => "叁", _ => Position.ToString() };
    public string ScoreLabel => Score.ToString("0.0");
    public string Description => $"{(IsTie ? "并列" : "")}第 {Position} 名，{ScoreLabel} 分";
}
