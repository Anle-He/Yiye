using Yiye.Models;

namespace Yiye.Presentation;

public sealed class ShowcaseCard(DashboardShowcaseItem value, int position = 0)
{
    public string PositionLabel => position.ToString("00");
    public bool IsLead => position == 1;
    public string WorkId => value.WorkId;
    public string Title => value.Title;
    public string Kind => value.Kind;
    public string? PrimaryCoverPath => value.PrimaryCoverPath;
    public string RankLabel => value.AggregateRank?.ToString("0.0") ?? "未评分";
}
