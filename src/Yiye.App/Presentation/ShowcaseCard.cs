using System.ComponentModel;
using System.Globalization;
using Yiye.Models;

namespace Yiye.Presentation;

public sealed class ShowcaseCard(DashboardShowcaseItem value, int position = 0, bool isLast = false) : INotifyPropertyChanged
{
    public bool IsLead => position == 1;
    public bool IsLast => isLast;
    public string WorkId => value.WorkId;
    public string Title => value.Title;
    public string CoverTitle => CoverText.KeepLastPair(Title);
    public string? Author => value.Author;
    public string Kind => value.Kind;
    internal string? RankAuthor { get; init; }
    public string RankCredit => Kind == "screen" ? CompletionDateLabel : RankAuthor ?? string.Empty;
    public string RankToolTip => Kind == "screen" ? $"{Title}\n{CompletionDateDescription}"
        : string.IsNullOrWhiteSpace(Author) ? Title : $"{Title}\n{Author}";
    public event PropertyChangedEventHandler? PropertyChanged;
    public string? PrimaryCoverPath { get; private set; } = value.PrimaryCoverPath;

    internal void UpdateCover(string? path)
    {
        if (PrimaryCoverPath == path) return;
        PrimaryCoverPath = path;
        PropertyChanged?.Invoke(this, new(nameof(PrimaryCoverPath)));
    }

    public string CompletionDateLabel => value.LatestCompletedOn.ToString("M月d日", CultureInfo.InvariantCulture);
    public string CompletionDateDescription => $"完成日期 {value.LatestCompletedOn.ToString("yyyy年M月d日", CultureInfo.InvariantCulture)}";
}
