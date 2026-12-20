using Yiye.Models;

namespace Yiye.Presentation;

/// <summary>All dashboard sections describe the same set of completed works.</summary>
public sealed record DashboardOverview(int BookCount, int ScreenCount)
{
    public int CompletedWorkCount => BookCount + ScreenCount;
    public double BookShare => CompletedWorkCount == 0 ? 0 : (double)BookCount / CompletedWorkCount;
    public double ScreenShare => CompletedWorkCount == 0 ? 0 : (double)ScreenCount / CompletedWorkCount;
    public IReadOnlyList<ShowcaseCard> RecentWorks { get; private init; } = [];
    public IReadOnlyList<ShowcaseCard> TopBooks { get; private init; } = [];
    public IReadOnlyList<ShowcaseCard> TopScreens { get; private init; } = [];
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
            TopBooks = TopRated(completed, "book"),
            TopScreens = TopRated(completed, "screen"),
            TopAuthors = AuthorCard.CreateShelf(authors ?? [])
        };
    }

    private static ShowcaseCard[] TopRated(IEnumerable<DashboardShowcaseItem> works, string kind) =>
        works.Where(item => item.Kind == kind && item.AggregateRank is not null)
            .OrderByDescending(item => item.AggregateRank)
            .ThenByDescending(item => item.RatingCount)
            .ThenByDescending(item => item.LatestCompletedOn)
            .Take(3)
            .Select((item, index) => new ShowcaseCard(item, index + 1))
            .ToArray();
}
