using Yiye.Models;
using Yiye.Presentation;

namespace Yiye.Tests;

public sealed class ShelfPaginationTests
{
    [Theory]
    [InlineData(1, 1)]
    [InlineData(924, 452)]
    [InlineData(1224, 543)]
    [InlineData(1224, 544)]
    [InlineData(2150, 1160)]
    public void MixedLibraryKeepsEachGroupInOrderAndEveryWorkReachable(double width, double height)
    {
        var works = Enumerable.Range(1, 263)
            .Select(index => Card(index, index % 3 == 0 ? "screen" : "book")).ToArray();
        var pages = new ShelfPagination();
        pages.SetItems(works);
        Assert.True(pages.Resize(width, height));
        Assert.False(pages.Resize(width, height));
        Assert.Equal(works.OrderBy(work => work.Kind), Enumerable.Range(0, pages.Count).SelectMany(page => pages[page]));
        for (var page = 0; page < pages.Count; page++)
        {
            Assert.NotEmpty(pages[page]);
            Assert.All(pages[page], card => Assert.Equal(page, pages.PageOf(card.Id)));
        }
        Assert.Equal(-1, pages.PageOf("missing"));
    }

    [Fact]
    public void GroupHeadingsAndPartialRowsConsumeSpaceBeforeAnotherKindFits()
    {
        var pages = new ShelfPagination();
        var cards = new[] { Card(1), Card(2, "screen"), Card(3, "screen"), Card(4, "screen") };
        pages.SetItems(cards);
        // Two columns. Each group needs 64 units and at least one 208-unit row.
        pages.Resize(264, 543);
        Assert.Single(pages[0]);
        pages.Resize(264, 544);
        Assert.Equal(cards[..3], pages[0]);
        Assert.Same(cards[3], Assert.Single(pages[1]));
        pages.Resize(264, 752);
        Assert.Equal(cards, pages[0]);
        Assert.Equal(1, pages.Count);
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
