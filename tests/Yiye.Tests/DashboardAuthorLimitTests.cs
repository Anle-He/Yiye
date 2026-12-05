using Yiye.Models;

namespace Yiye.Tests;

public sealed class DashboardAuthorLimitTests
{
    [Fact]
    public async Task AuthorLimit_ReturnsRequestedLeadersWithStableTieOrdering()
    {
        await using var context = await TempDatabase.CreateAsync();
        async Task AddRatedAuthor(string author, int dimensionScore, int ratings = 1)
        {
            var work = new MediaWork { Title = author, Author = author, Kind = "book" };
            await context.Works.AddWorkAsync(work);
            for (var index = 0; index < ratings; index++)
                await context.Experiences.AddExperienceAsync(new MediaExperience
                {
                    WorkId = work.Id, CompletedOn = new DateOnly(2026, 10, index + 1),
                    Allure = 3, Immersion = dimensionScore, Rationality = dimensionScore, Illumination = dimensionScore
                });
        }

        // Insert in an order different from score, rating-count and author ordering.
        for (var index = 19; index >= 0; index--)
            await AddRatedAuthor($"Other{index:00}", 3);
        await AddRatedAuthor("BetaTie", 4);
        await AddRatedAuthor("AlphaTie", 4);
        await AddRatedAuthor("ZRepeated", 4, ratings: 2);
        await AddRatedAuthor("ZuluHigh", 5);

        var expected = new[] { "ZuluHigh", "ZRepeated", "AlphaTie", "BetaTie" }
            .Concat(Enumerable.Range(0, 20).Select(index => $"Other{index:00}")).ToArray();
        var defaults = (await context.Dashboard.GetDashboardShowcaseAsync()).TopAuthors;
        Assert.Equal(expected.Take(8), defaults.Select(author => author.Author));
        Assert.Equal(Enumerable.Range(1, 8), defaults.Select(author => author.Position));
        Assert.Equal(5.0, defaults[0].Score);
        Assert.Equal(defaults[1].Score, defaults[2].Score);
        Assert.Equal(2, defaults[1].RatingCount);

        var smaller = (await context.Dashboard.GetDashboardShowcaseAsync(authorLimit: 3)).TopAuthors;
        Assert.Equal(expected.Take(3), smaller.Select(author => author.Author));
        var minimum = (await context.Dashboard.GetDashboardShowcaseAsync(authorLimit: 0)).TopAuthors;
        Assert.Equal(expected[0], Assert.Single(minimum).Author);
        var maximum = (await context.Dashboard.GetDashboardShowcaseAsync(authorLimit: 99)).TopAuthors;
        Assert.Equal(expected.Take(20), maximum.Select(author => author.Author));
    }
}
