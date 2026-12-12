using Yiye.Models;

namespace Yiye.Presentation;

public sealed record WorkTagStanding(WorkTag Tag, int Position, int RatedCount, string Grade)
{
    public string AccessibleLabel => $"{Tag.Name}，{Grade} 档，标签内第 {Position} 名，共 {RatedCount} 部已评分作品";

    public static IReadOnlyDictionary<string, WorkTagStanding> ForTag(WorkTag tag, IEnumerable<MediaWork> library)
    {
        var rated = library.Where(work => work.Kind == tag.Kind && work.AggregateRank.HasValue &&
                work.Tags.Any(candidate => candidate.Id == tag.Id))
            .OrderByDescending(work => work.AggregateRank).ToArray();
        var standings = new Dictionary<string, WorkTagStanding>(rated.Length);
        var position = 1;
        var count = rated.Length;
        for (var index = 0; index < count; index++)
        {
            if (index > 0 && rated[index].AggregateRank != rated[index - 1].AggregateRank)
                position = index + 1;
            var grade = position <= Math.Max(1, count / 10) ? "S"
                : position <= count * 3L / 10 ? "A"
                : position <= count * 7L / 10 ? "B"
                : "C";
            standings.Add(rated[index].Id, new WorkTagStanding(tag, position, count, grade));
        }
        return standings;
    }
}
