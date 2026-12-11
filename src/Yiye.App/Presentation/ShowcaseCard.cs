using System.Globalization;
using Yiye.Models;

namespace Yiye.Presentation;

public sealed class ShowcaseCard(DashboardShowcaseItem value, int position = 0, bool isLast = false)
{
    public string PositionLabel => position.ToString("00");
    public bool IsLead => position == 1;
    public bool IsLast => isLast;
    public string WorkId => value.WorkId;
    public string Title => value.Title;
    public string CoverTitle
    {
        get
        {
            var title = value.Title;
            var elements = StringInfo.ParseCombiningCharacters(title);
            if (elements.Length < 2) return title;

            // Leave at least two characters together at the end of a wrapped cover title.
            var last = elements[^1];
            return char.IsWhiteSpace(title, last) || char.IsWhiteSpace(title, elements[^2])
                ? title
                : title.Insert(last, "\u2060");
        }
    }
    public string? Author => value.Author;
    public string Kind => value.Kind;
    public string? PrimaryCoverPath => value.PrimaryCoverPath;
    public string CompletionDateLabel => value.LatestCompletedOn.ToString("M月d日", CultureInfo.InvariantCulture);
    public string CompletionDateDescription => $"完成日期 {value.LatestCompletedOn.ToString("yyyy年M月d日", CultureInfo.InvariantCulture)}";
    public string RankLabel => value.AggregateRank?.ToString("0.0") ?? "未评分";
}
