using Yiye.Presentation;
using Yiye.Models;

namespace Yiye.Tests;

public sealed class ExperienceArchiveCardTests
{
    [Fact]
    public void CompletedCardShowsTheCompletionDateAndAnyEnteredScores()
    {
        var card = new ExperienceArchiveCard
        {
            ArchiveNumber = 2,
            Experience = new MediaExperience
            {
                WorkId = "work",
                StartedOn = new DateOnly(2026, 8, 26),
                CompletedOn = new DateOnly(2026, 8, 28),
                Immersion = 5
            }
        };

        Assert.True(card.HasAnyRating);
        Assert.Equal(5, card.Immersion);
        Assert.Null(card.RankLabel);
        Assert.Equal("第 2 次 2026.08.28", card.AccessibleHeading);
    }

    [Fact]
    public void LongNotePreviewLeavesTheFullNoteIntactAndDoesNotSplitASurrogatePair()
    {
        var prefix = new string('长', 1023);
        var note = prefix + "📖" + new string('文', 12000);
        var card = new ExperienceArchiveCard
        {
            ArchiveNumber = 1,
            Experience = new MediaExperience { WorkId = "work", Notes = note }
        };

        Assert.Equal(prefix + "…", card.NotesPreview);
        Assert.Equal(note, card.Notes);
    }
}
