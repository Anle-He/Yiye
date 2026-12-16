using Yiye.Models;
using Yiye.Presentation;

namespace Yiye.Tests;

public sealed class ShelfPaginationTests
{
    [Theory]
    [InlineData(1, 1)]
    [InlineData(924, 452)]
    [InlineData(1180, 415)]
    [InlineData(1180, 416)]
    [InlineData(2150, 1160)]
    public void PagingPreservesTheGlobalOrderAndEveryWorkIsReachable(double width, double height)
    {
        var works = Enumerable.Range(1, 263)
            .Select(index => Card(index, index % 3 == 0 ? "screen" : "book")).ToArray();
        var pages = new ShelfPagination();
        pages.SetItems(works);
        Assert.True(pages.Resize(width, height));
        Assert.False(pages.Resize(width, height));
        Assert.Equal(works, Enumerable.Range(0, pages.Count).SelectMany(page => pages[page]));
        for (var page = 0; page < pages.Count; page++)
        {
            Assert.NotEmpty(pages[page]);
            Assert.All(pages[page], card => Assert.Equal(page, pages.PageOf(card.Id)));
        }
        Assert.Equal(-1, pages.PageOf("missing"));
    }

    [Fact]
    public void FourteenBooksAndFiveScreensFitOnOneTenColumnShelf()
    {
        var pages = new ShelfPagination();
        var cards = Enumerable.Range(0, 19).Select(i => Card(i, i < 14 ? "book" : "screen")).ToArray();
        pages.SetItems(cards);
        pages.Resize(1180, 416);
        Assert.Equal(1, pages.Count);
        Assert.Equal(cards, pages[0]);

        pages.Resize(1179, 416);
        Assert.Equal(2, pages.Count);
        Assert.Equal(cards[..18], pages[0]);
        Assert.Same(cards[18], Assert.Single(pages[1]));
        Assert.Equal(1, pages.PageOf(cards[18].Id));
        pages.Resize(1180, 416);
        Assert.Equal(0, pages.PageOf(cards[18].Id));
    }

    [Fact]
    public void RatingSortPutsTheHighestRatedWorkFirstAcrossKinds()
    {
        var selection = new LibrarySelection();
        var works = new[]
        {
            new MediaWork { Title = "未评分", Kind = "book" },
            new MediaWork { Title = "书", Kind = "book", AggregateRank = 3.3 },
            new MediaWork { Title = "电影", Kind = "screen", AggregateRank = 3.7 },
            new MediaWork { Title = "剧集", Kind = "screen", AggregateRank = 2.8 }
        };
        selection.SetSortOrder("rating");
        var pages = new ShelfPagination();
        pages.SetItems(selection.Filter(works));
        pages.Resize(236, 208);
        Assert.Equal(["电影", "书"], pages[0].Select(card => card.Title));
        Assert.Equal(["剧集", "未评分"], pages[1].Select(card => card.Title));
    }

    [Fact]
    public void EmptyResultsAndNewFiltersResetPriorSlices()
    {
        var pages = new ShelfPagination();
        pages.SetItems([Card(0)]);
        pages.Resize(980, 440);
        pages.SetItems([]);
        pages.Resize(980, 440);
        Assert.Equal(1, pages.Count);
        Assert.Empty(pages[0]);
        Assert.Equal(-1, pages.PageOf("0"));
        Assert.Equal(1, ShelfPagination.MonthsPerPage(1, 1));
        Assert.Equal(6, ShelfPagination.MonthsPerPage(660, 464));
    }

    private static WorkCard Card(int id, string kind = "book") =>
        new(new MediaWork { Id = id.ToString(), Title = $"作品 {id}", Kind = kind });
}
