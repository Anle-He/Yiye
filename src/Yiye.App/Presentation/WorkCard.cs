using Yiye.Models;

namespace Yiye.Presentation;

public sealed record WorkCard(MediaWork Value)
{
    public WorkTagStanding? TagStanding { get; init; }
    public string Id => Value.Id;
    public string Title => Value.Title;
    public string CoverTitle => CoverText.KeepLastPair(Title);
    public string? Subtitle => Value.Subtitle;
    public string? Author => Value.Author;
    public string Kind => Value.Kind;
    public string? PrimaryCoverPath => Value.PrimaryCoverPath;
    public double? AggregateRank => Value.AggregateRank;
    public DateOnly? LatestActivityOn => Value.LatestActivityOn;

    public bool HasAuthor => Kind == "book" && !string.IsNullOrWhiteSpace(Author);
    public string KindLabel => Kind == "book" ? "书籍" : "影视";
    public string AggregateRankLabel => AggregateRank is null
        ? "暂无评分"
        : $"{AggregateRank:0.0} / {RatingScale.RankMaximum:0.0}";
    public bool HasAggregateRank => AggregateRank is not null;
    public string AggregateRankValueLabel => AggregateRank?.ToString("0.0") ?? string.Empty;
    public string AggregateScoreTier => ScorePresentation.Tier(AggregateRank);
    public string AggregateScoreTierLabel => AggregateScoreTier switch
    {
        "gold" => "金星",
        "silver" => "银星",
        _ => "铜星"
    };
    public string AggregateRatingMarkLabel => $"{AggregateScoreTierLabel}（{AggregateRankLabel}）";
    public string CoverRatingMarkLabel => TagStanding is { } standing
        ? $"{AggregateRatingMarkLabel}。{standing.AccessibleLabel}"
        : AggregateRatingMarkLabel;
    public string ShelfDescription => (HasAuthor ? $"{Author}。" : "") +
        (HasAggregateRank ? CoverRatingMarkLabel : AggregateRankLabel);
}
