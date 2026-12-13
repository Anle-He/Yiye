namespace Yiye.Tests;

public sealed class LibraryNavigationTests
{
    [Theory]
    [InlineData(LibraryPageKind.Home)]
    [InlineData(LibraryPageKind.Library)]
    public void DetailAndNotesKeepSeparateOffsetsAndReturnToTheirOrigin(LibraryPageKind origin)
    {
        var nav = new LibraryNavigation();
        nav.ShowSection(origin);
        var first = nav.Open(LibraryPageKind.Detail, "a", 0);
        Assert.False(first.RestoreDetail);
        Assert.Equal(origin, nav.BackPage);
        nav.Open(LibraryPageKind.WorkThoughts, "a", 285);
        Assert.Equal(LibraryPageKind.Thoughts, nav.Section);
        Assert.Equal(LibraryPageKind.Detail, nav.BackPage);
        var detail = nav.Open(LibraryPageKind.Detail, "a", 71);
        Assert.Equal(285, detail.Offset);
        Assert.True(detail.RestoreDetail);
        Assert.Equal(origin, nav.Section);
        Assert.Equal(origin, nav.BackPage);
        Assert.Equal(71, nav.Open(LibraryPageKind.WorkThoughts, "a", 290).Offset);
        Assert.False(nav.IsCurrent(first));
    }

    [Fact]
    public void OpeningFromThoughtsReturnsToThatListWithoutLooping()
    {
        var nav = new LibraryNavigation();
        nav.ShowSection(LibraryPageKind.Thoughts);
        nav.Open(LibraryPageKind.WorkThoughts, "a", 123);
        nav.Open(LibraryPageKind.Detail, "a", 28);
        Assert.Equal(LibraryPageKind.Thoughts, nav.Section);
        Assert.Equal(LibraryPageKind.WorkThoughts, nav.BackPage);
        var notes = nav.Open(LibraryPageKind.WorkThoughts, "a", 99);
        Assert.Equal(28, notes.Offset);
        Assert.Equal(LibraryPageKind.Thoughts, nav.BackPage);
        nav.ShowSection(LibraryPageKind.Thoughts);
        Assert.Equal(123, nav.ThoughtsListOffset);
        Assert.Null(nav.WorkId);
        Assert.Null(nav.BackPage);
    }

    [Fact]
    public void ReopeningAfterAChangeRejectsStaleLoadsEvenForTheSameId()
    {
        var nav = new LibraryNavigation();
        var original = nav.Open(LibraryPageKind.Detail, "a", 0);
        var refresh = nav.Open(LibraryPageKind.Detail, "a", 100);
        Assert.False(nav.IsCurrent(original));
        Assert.Equal(100, refresh.Offset);
        var other = nav.Open(LibraryPageKind.Detail, "b", 110);
        Assert.False(nav.IsCurrent(refresh));
        Assert.Equal(0, other.Offset);
        Assert.False(other.RestoreDetail);
        nav.ShowSection(LibraryPageKind.Library);
        var reopened = nav.Open(LibraryPageKind.Detail, "a", 0);
        Assert.False(nav.IsCurrent(other));
        Assert.True(nav.IsCurrent(reopened));
        Assert.False(reopened.RestoreDetail);
        nav.Invalidate();
        Assert.False(nav.IsCurrent(reopened));
    }
}
