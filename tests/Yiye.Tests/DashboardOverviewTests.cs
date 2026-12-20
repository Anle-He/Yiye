using Yiye.Models;
using Yiye.Presentation;

namespace Yiye.Tests;

public sealed class DashboardOverviewTests
{
    [Fact]
    public void CompletedWorks_CountEachWorkOnceAcrossRepeatedCompletions()
    {
        var book = new DashboardShowcaseItem { WorkId = "book", Kind = "book", CompletionCount = 5 };
        var overview = DashboardOverview.FromCompletedWorks([
            book, book,
            new() { WorkId = "film", Kind = "screen", CompletionCount = 2 },
            new() { WorkId = "saved-book", Kind = "book", CompletionCount = 0 }
        ]);

        Assert.Equal(1, overview.BookCount);
        Assert.Equal(1, overview.ScreenCount);
        Assert.Equal(2, overview.CompletedWorkCount);
        Assert.Equal(0.5, overview.BookShare);
        Assert.Equal(0.5, overview.ScreenShare);
    }

    [Fact]
    public void EmptyCollection_HasZeroCountsAndShares()
    {
        var overview = DashboardOverview.FromCompletedWorks([]);

        Assert.Equal(0, overview.CompletedWorkCount);
        Assert.Equal(0, overview.BookShare);
        Assert.Equal(0, overview.ScreenShare);
    }

    [Fact]
    public void DashboardKeepsUnratedWorksOnTimelineAndRanksEachKindSeparately()
    {
        var items = Enumerable.Range(1, 7).Select(index => new DashboardShowcaseItem
        {
            WorkId = index.ToString(), Kind = index == 4 ? "screen" : "book",
            LatestCompletedOn = new DateOnly(2026, 2, index), CompletionCount = 1,
            AggregateRank = index == 7 ? null : index == 1 ? 4.5 : 3.5,
            RatingCount = index == 2 ? 2 : 1
        }).ToList();
        items.Add(items[0]);
        items.Add(new DashboardShowcaseItem { WorkId = "unfinished", AggregateRank = 5 });

        var overview = DashboardOverview.FromCompletedWorks(items);

        Assert.Equal(7, overview.CompletedWorkCount);
        Assert.Equal(["7", "6", "5", "4", "3", "2"], overview.RecentWorks.Select(work => work.WorkId));
        Assert.True(overview.RecentWorks.First().IsLead);
        Assert.True(overview.RecentWorks.Last().IsLast);
        Assert.Single(overview.RecentWorks, work => work.IsLast);
        Assert.Equal(["1", "2", "6", "5", "3"], overview.TopBooks.Select(work => work.WorkId));
        Assert.Equal([1, 2], overview.BookRanks.Select(rank => rank.Position));
        Assert.Equal(4, overview.BookRanks[1].Works.Count);
        Assert.Equal("4", Assert.Single(overview.TopScreens).WorkId);
    }

    [Fact]
    public void HighScoresKeepWholeTiesAcrossTheFirstThreeDistinctScoresForEachKind()
    {
        var items = new[] { "book", "screen" }.SelectMany(kind =>
            new double?[] { 3.1, 3.5, null, 2.9, 3.5, 3.1, 3.3, 3.1 }.Select((score, index) =>
                new DashboardShowcaseItem
                {
                    WorkId = $"{kind}-{index}", Kind = kind, CompletionCount = 1,
                    AggregateRank = score, RatingCount = index == 1 ? 2 : 1,
                    LatestCompletedOn = new DateOnly(2026, 12, index + 1)
                }));

        var overview = DashboardOverview.FromCompletedWorks(items);

        foreach (var (kind, ranks) in new[] { ("book", overview.BookRanks), ("screen", overview.ScreenRanks) })
        {
            Assert.Equal(["壹", "贰", "叁"], ranks.Select(rank => rank.PositionLabel));
            Assert.Equal([3.5, 3.3, 3.1], ranks.Select(rank => rank.Score));
            Assert.Equal([true, false, true], ranks.Select(rank => rank.IsTie));
            Assert.Equal([2, 1, 3], ranks.Select(rank => rank.Works.Count));
            Assert.Equal(new[] { 1, 4, 6, 7, 5, 0 }.Select(i => $"{kind}-{i}"),
                ranks.SelectMany(rank => rank.Works).Select(card => card.WorkId));
            Assert.All(ranks[0].Works, card => Assert.True(card.IsLead));
        }
    }

    [Fact]
    public void IndexEntriesDistinguishAuthorsAndUseTheLatestViewingDateForScreens()
    {
        var books = new[] { "托马斯·曼", "海因里希·曼", "齐格蒙特·鲍曼", "齐格蒙特·鲍曼", null }
            .Select((author, i) => new DashboardShowcaseItem
            {
                WorkId = $"book-{i}", Title = $"书籍 {i}", Author = author, CompletionCount = 1, AggregateRank = 3.3
            });
        var overview = DashboardOverview.FromCompletedWorks(books.Append(new DashboardShowcaseItem
        {
            WorkId = "film", Kind = "screen", Title = "影片", CompletionCount = 2, AggregateRank = 3.3,
            FirstCompletedOn = new DateOnly(2025, 10, 2), LatestCompletedOn = new DateOnly(2026, 3, 7)
        }));

        var entries = Assert.Single(overview.BookRanks).Works;
        Assert.Equal(["托马斯·曼", "海因里希·曼", "鲍曼", "鲍曼", ""], entries.Select(item => item.RankCredit));
        Assert.Contains("齐格蒙特·鲍曼", entries[2].RankToolTip);
        Assert.Equal(entries[4].Title, entries[4].RankToolTip);
        var film = Assert.Single(overview.TopScreens);
        Assert.Equal("3月7日", film.RankCredit);
        Assert.Contains("2026年3月7日", film.RankToolTip);
    }
}
