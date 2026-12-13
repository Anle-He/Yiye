using Yiye.Models;
using Yiye.Presentation;

namespace Yiye.Tests;

public sealed class CoverTextTests
{
    [Theory]
    [InlineData("没有封面的书", "没有封面的\u2060书")]
    [InlineData("📚书", "📚\u2060书")]
    [InlineData("画e\u0301", "画\u2060e\u0301")]
    [InlineData("书", "书")]
    [InlineData("A B", "A B")]
    public void CoverTitlesProtectTheLastTwoTextElementsWithoutAffectingSearchOrSpeech(string title, string expected)
    {
        var library = new WorkCard(new MediaWork { Title = title, Kind = "book" });
        var home = new ShowcaseCard(new DashboardShowcaseItem { Title = title });
        Assert.Equal(expected, library.CoverTitle);
        Assert.Equal(expected, home.CoverTitle);
        Assert.Equal(title, library.Title);
        Assert.Equal(title, home.Title);
    }
}
