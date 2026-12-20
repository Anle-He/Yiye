using Yiye.Models;
using Yiye.Presentation;

namespace Yiye.Tests;

public sealed class WorkTagStandingTests
{
    private static readonly WorkTag BookTag = new("book-tag", "建筑美学", "book");
    private static readonly WorkTag ScreenTag = new("screen-tag", "建筑美学", "screen");

    [Theory]
    [InlineData(2, "S")]
    [InlineData(3, "A")]
    [InlineData(6, "A")]
    [InlineData(7, "B")]
    [InlineData(14, "B")]
    [InlineData(15, "C")]
    public void UsesCumulativePercentileBoundaries(int position, string grade)
    {
        var library = Enumerable.Range(0, 20).Select(index => Rated(3.9 - index / 10d, BookTag)).ToArray();
        var standing = WorkTagStanding.ForTag(BookTag, library)[library[position - 1].Id];
        Assert.Equal((position, 20, grade), (standing.Position, standing.RatedCount, standing.Grade));
    }

    [Fact]
    public void TiesShareTheHigherGradeAtACutoff()
    {
        var library = Enumerable.Range(0, 20).Select(index => Rated(3.9 - Math.Max(1, index - 1) / 10d, BookTag)).ToArray();
        library[0] = Rated(3.9, BookTag);

        var standings = WorkTagStanding.ForTag(BookTag, library);
        foreach (var work in library[1..3])
        {
            var standing = standings[work.Id];
            Assert.Equal((2, 20, "S"), (standing.Position, standing.RatedCount, standing.Grade));
        }
        Assert.Equal(4, standings[library[3].Id].Position);
    }

    [Fact]
    public void TwoTiedBooksShareFirstPlaceEvenWhenASameNamedScreenTagScoresHigher()
    {
        var selection = new LibrarySelection();
        selection.ToggleTag(BookTag);
        var cards = selection.Filter([Rated(3.3, BookTag), Rated(3.3, BookTag), Rated(3.9, ScreenTag)]);

        Assert.Equal(2, cards.Count);
        Assert.All(cards, card => Assert.Equal(new WorkTagStanding(BookTag, 1, 2, "S"), card.TagStanding));
    }

    [Fact]
    public void ParentRanksTheWholeGroupOnceAndSwitchingToAChildRecalculatesItsOwnStanding()
    {
        var parent = new WorkTag("history", "中国史", "book");
        var qin = new WorkTag("qin", "中国史/秦汉", "book", ParentId: parent.Id);
        var ming = new WorkTag("ming", "中国史/元明清", "book", ParentId: parent.Id);
        var otherKind = new WorkTag("film", "中国史/秦汉", "screen", ParentId: "screen-history");
        var library = new[]
        {
            Rated(3.5, qin), Rated(3.5, parent), Rated(2.6, ming), Rated(2.3, parent, qin, ming),
            Rated(null, ming), Rated(4, otherKind)
        };
        var selection = new LibrarySelection();
        selection.ToggleTag(parent);
        var all = selection.Filter(library);
        Assert.Equal(5, all.Count);
        Assert.Equal(new WorkTagStanding(parent, 1, 4, "S"), all[0].TagStanding);
        Assert.Equal(all[0].TagStanding, all[1].TagStanding);
        Assert.Equal(new WorkTagStanding(parent, 3, 4, "C"), all[2].TagStanding);
        Assert.Null(all[4].TagStanding);

        selection.ToggleTag(ming);
        Assert.Equal(ming.Id, Assert.Single(selection.SelectedTagIds));
        var subset = selection.Filter(library);
        Assert.Equal(3, subset.Count);
        Assert.Equal(new WorkTagStanding(ming, 1, 2, "S"), subset[0].TagStanding);
        selection.ToggleTag(qin);
        var both = Assert.Single(selection.Filter(library));
        Assert.Equal(library[3].Id, both.Id);
        Assert.Null(both.TagStanding);
        selection.ToggleTag(parent);
        Assert.Equal(parent.Id, Assert.Single(selection.SelectedTagIds));
        Assert.Equal(5, selection.Filter(library).Count);
        selection.ToggleTag(otherKind);
        Assert.Equal(new WorkTagStanding(otherKind, 1, 1, "S"), Assert.Single(selection.Filter(library)).TagStanding);
    }

    [Fact]
    public void SmallGroupsStillHaveGradesAndSameNamedTagsAreIndependent()
    {
        var secondTag = new WorkTag("another-book-tag", "会重读", "book");
        var book = Rated(2.5, BookTag, secondTag);
        var library = new[]
        {
            book, Rated(3.3, BookTag), Rated(null, BookTag), Rated(3.9, ScreenTag)
        };

        var standings = WorkTagStanding.ForTag(BookTag, library);
        Assert.Equal(new WorkTagStanding(BookTag, 2, 2, "C"), standings[book.Id]);
        Assert.Equal(new WorkTagStanding(secondTag, 1, 1, "S"), WorkTagStanding.ForTag(secondTag, library)[book.Id]);
        Assert.False(standings.ContainsKey(library[2].Id));
        Assert.Equal(new WorkTagStanding(ScreenTag, 1, 1, "S"),
            Assert.Single(WorkTagStanding.ForTag(ScreenTag, library)).Value);
    }

    [Fact]
    public void OnlySingleTagCoverResultsShowStandingsFromTheCompleteTagCohort()
    {
        var secondTag = new WorkTag("read-again", "会重读", "book");
        var work = new MediaWork { Title = "找得到的书", Kind = "book", AggregateRank = 2, Tags = [BookTag, secondTag] };
        var library = new[] { work, Rated(3.3, BookTag), Rated(3.9, ScreenTag) };
        var selection = new LibrarySelection();
        selection.SetFilter("book", "找得到");
        Assert.Null(Assert.Single(selection.Filter(library)).TagStanding);

        selection.ToggleTag(BookTag);
        Assert.Equal(new WorkTagStanding(BookTag, 2, 2, "C"), Assert.Single(selection.Filter(library)).TagStanding);
        Assert.Null(Assert.Single(selection.Filter(library, showTagStandings: false)).TagStanding);
        selection.SetSortOrder("rating");
        Assert.Equal("C", Assert.Single(selection.Filter(library)).TagStanding?.Grade);

        selection.ToggleTag(secondTag);
        Assert.Null(Assert.Single(selection.Filter(library)).TagStanding);
    }

    [Theory]
    [InlineData("#")]
    [InlineData("＃")]
    public void TagOnlySearchExcludesTitlesAndKeepsTheCurrentKind(string prefix)
    {
        var titled = new MediaWork { Title = BookTag.Name, Kind = "book" };
        var tagged = Rated(2.3, BookTag);
        var works = new[] { titled, tagged, Rated(3.9, ScreenTag) };
        var selection = new LibrarySelection();
        selection.SetFilter("book", BookTag.Name);
        Assert.Equal(2, selection.Filter(works).Count);

        selection.SetFilter("book", $"{prefix} {BookTag.Name}");
        var card = Assert.Single(selection.Filter(works));
        Assert.Equal(tagged.Id, card.Id);
        Assert.Null(card.TagStanding);
    }

    private static MediaWork Rated(double? score, params WorkTag[] tags) =>
        new() { Title = "测试作品", Kind = tags[0].Kind, AggregateRank = score, Tags = tags };
}
