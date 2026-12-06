using Yiye.Models;
using Yiye.Presentation;

namespace Yiye.Tests;

public sealed class HistoricalExperienceTests
{
    [Fact]
    public async Task HistoricalProgressFormatsAndCascadesOnDelete()
    {
        await using var context = await TempDatabase.CreateAsync();
        var work = new MediaWork { Title = "history", Kind = "book" };
        await context.Works.AddWorkAsync(work);
        var active = new MediaExperience { WorkId = work.Id, StartedOn = new DateOnly(2026, 1, 1), Notes = "original note" };
        var undated = new MediaExperience { WorkId = work.Id, Notes = "undated note" };
        await context.Experiences.AddExperienceAsync(active);
        await context.Experiences.AddExperienceAsync(undated);
        await context.SeedHistoricalProgressAsync(active.Id, new DateOnly(2026, 1, 2));

        var progress = await context.Experiences.GetHistoricalProgressAsync(active.Id);
        Assert.Equal("2026-01-02　1 分钟", new ProgressCard(Assert.Single(progress)).DisplayText);
        Assert.Empty(await context.Experiences.GetHistoricalProgressAsync(undated.Id));

        await context.Experiences.DeleteExperienceAsync(active.Id, work.Id);
        Assert.Empty(await context.Experiences.GetHistoricalProgressAsync(active.Id));
        Assert.Equal(undated.Id, Assert.Single(await context.Experiences.GetExperiencesAsync(work.Id)).Id);
    }
}
