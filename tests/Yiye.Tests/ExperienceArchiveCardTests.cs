using Yiye.Presentation;
using Yiye.Models;

namespace Yiye.Tests;

public sealed class ExperienceArchiveCardTests
{
    [Theory]
    [InlineData(3, null, null, null)]
    [InlineData(null, 5, null, null)]
    [InlineData(null, null, 4, null)]
    [InlineData(null, null, null, 2)]
    public void PartialRating_RemainsVisibleWithoutAnOverallScore(int? allure, int? immersion, int? rationality, int? illumination)
    {
        var card = new ExperienceArchiveCard
        {
            ArchiveNumber = 1,
            Experience = new MediaExperience
            {
                WorkId = "work",
                Allure = allure,
                Immersion = immersion,
                Rationality = rationality,
                Illumination = illumination
            }
        };

        Assert.True(card.HasAnyRating);
        Assert.False(card.HasCompleteRating);
        Assert.Null(card.Experience.Rank);
        Assert.Equal(allure, card.Allure);
        Assert.Equal(immersion, card.Immersion);
        Assert.Equal(rationality, card.Rationality);
        Assert.Equal(illumination, card.Illumination);
    }

    [Fact]
    public void ArchiveCopy_UsesOnlyTheCompletionDate()
    {
        var multiDay = new ExperienceArchiveCard
        {
            ArchiveNumber = 2,
            Experience = new MediaExperience
            {
                WorkId = "work",
                StartedOn = new DateOnly(2026, 8, 26),
                CompletedOn = new DateOnly(2026, 8, 28)
            }
        };
        Assert.Equal("2026.08.28", multiDay.EndDateLabel);
        Assert.Equal("08.28", multiDay.CompletionMonthDayLabel);
        Assert.Equal("2026", multiDay.CompletionYearLabel);
        Assert.Equal("周五", multiDay.CompletionWeekdayLabel);
    }
}
