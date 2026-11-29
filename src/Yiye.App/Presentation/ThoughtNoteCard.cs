using Yiye.Models;

namespace Yiye.Presentation;

public sealed class ThoughtNoteCard(ThoughtNote value)
{
    public ThoughtNote Value { get; } = value;
    public string Content => Value.Content;
    public string DateLabel => Value.LoggedOn.ToString("yyyy.MM.dd");
    public string LocationLabel => Value.Location ?? string.Empty;
    public bool HasLocation => !string.IsNullOrWhiteSpace(Value.Location);
    public string EditLabel => $"编辑 {DateLabel} 的随记";
}
