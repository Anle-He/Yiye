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
        Assert.Equal(["1", "2", "6"], overview.TopBooks.Select(work => work.WorkId));
        Assert.Equal("4", Assert.Single(overview.TopScreens).WorkId);
    }
}
