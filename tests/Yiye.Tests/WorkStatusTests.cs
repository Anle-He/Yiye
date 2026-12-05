using Yiye.Models;

namespace Yiye.Tests;

public sealed class WorkStatusTests
{
    [Fact]
    public async Task EditingHistory_DoesNotHideAnActiveExperience()
    {
        await using var context = await TempDatabase.CreateAsync();
        var work = new MediaWork { Title = "status-test", Kind = "book" };
        await context.Works.AddWorkAsync(work);

        var historical = new MediaExperience
        {
            WorkId = work.Id,
            StartedOn = new DateOnly(2026, 8, 1),
            CompletedOn = new DateOnly(2026, 8, 2),
            Allure = 3,
            Immersion = 4,
            Rationality = 4,
            Illumination = 3
        };
        await context.Experiences.AddExperienceAsync(historical);

        var active = new MediaExperience
        {
            WorkId = work.Id,
            StartedOn = new DateOnly(2026, 8, 3)
        };
        await context.Experiences.AddExperienceAsync(active);

        await context.Experiences.UpdateExperienceAsync(new MediaExperience
        {
            Id = historical.Id,
            WorkId = historical.WorkId,
            StartedOn = historical.StartedOn,
            CompletedOn = historical.CompletedOn,
            Allure = historical.Allure,
            Immersion = historical.Immersion,
            Rationality = historical.Rationality,
            Illumination = historical.Illumination,
            Notes = "edited",
            CreatedAt = historical.CreatedAt
        });

        Assert.Equal("in_progress", (await context.Works.GetWorkAsync(work.Id))?.Status);

        await context.Experiences.DeleteExperienceAsync(active.Id, work.Id);
        Assert.Equal("completed", (await context.Works.GetWorkAsync(work.Id))?.Status);
    }
}
