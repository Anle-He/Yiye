using System.Globalization;
using Yiye.Presentation;

namespace Yiye.Tests;

public sealed class TitleLineBalancerTests
{
    [Fact]
    public void WholeWords_TakePriorityOverFittingAllCharactersInTwoLines()
    {
        Assert.Equal("阿尔伯特\n爱因斯坦与世界",
            TitleLineBalancer.Balance("阿尔伯特爱因斯坦与世界", 90, EqualElementWidth));
    }

    [Fact]
    public void LinesAreBalancedByMeasuredWidth()
    {
        static double Measure(string value) => value.Sum(character => character is '长' or '城' ? 30d : 10d);

        Assert.Equal("长城\n与明代朝政", TitleLineBalancer.Balance("长城与明代朝政", 90, Measure));
    }

    [Theory]
    [InlineData(90, "长城\n与明代朝政")]
    [InlineData(60, "长城与\n明代朝政")]
    public void Connective_StaysWithFollowingPhraseWhenBothLinesFit(double width, string expected)
    {
        Assert.Equal(expected, TitleLineBalancer.Balance("长城与明代朝政", width, EqualElementWidth));
    }

    [Theory]
    [InlineData("Project 2026 年鉴", 100, "Project\n2026 年鉴")]
    [InlineData("We can’t stop", 80, "We can’t\nstop")]
    public void EnglishWordsAndNumbers_StayTogether(string title, double width, string expected)
    {
        static double Measure(string value) => value.Sum(character => character == ' ' ? 5d : character < 128 ? 8d : 15d);

        Assert.Equal(expected, TitleLineBalancer.Balance(title, width, Measure));
    }

    [Fact]
    public void Parentheses_RemainWithTheirEnclosedText()
    {
        const string title = "长城故事（明代朝政）";
        const string expected = "长城故事\n（明代朝政）";
        Assert.Equal(expected, TitleLineBalancer.Balance(title, 90, EqualElementWidth));
    }

    [Theory]
    [InlineData("长城👩‍🔬与明代朝政", "长城👩‍🔬\n与明代朝政")]
    public void GraphemeClusters_AreKeptIntact(string title, string expected)
    {
        Assert.Equal(expected, TitleLineBalancer.Balance(title, 90, EqualElementWidth));
    }

    [Theory]
    [InlineData("Supercalifragilisticexpialidocious")]
    public void TitlesWithoutACompleteTwoLineBreak_UseNativeWrapping(string title)
    {
        Assert.Equal(title, TitleLineBalancer.Balance(title, 90, EqualElementWidth));
    }

    private static double EqualElementWidth(string value) => StringInfo.ParseCombiningCharacters(value).Length * 15d;
}
