using Yiye.Models;

namespace Yiye.Presentation;

public sealed class ThoughtCard(ThoughtSummary value)
{
    public ThoughtSummary Value { get; } = value;
    public MediaWork Work => Value.Work;
    public string Id => Work.Id;
    public string Title => Work.Title;
    public string AuthorLabel => string.IsNullOrWhiteSpace(Work.Author)
        ? Work.Kind == "book" ? "书籍" : "影视"
        : Work.Author;
    public string KindGlyph => Work.Kind == "book" ? "书" : "影";
    public string? PrimaryCoverPath => Work.PrimaryCoverPath;
    public string Preview => !string.IsNullOrWhiteSpace(Value.LatestNote)
        ? Value.LatestNote
        : Value.Origin ?? string.Empty;
    public string PreviewLabel => !string.IsNullOrWhiteSpace(Value.LatestNote) ? "最近随记" : "缘起";
    public string NoteCountLabel => Value.NoteCount == 0 ? string.Empty : $"{Value.NoteCount} 则随记";
    public string UpdatedLabel => $"更新于 {Value.UpdatedAt.ToLocalTime():yyyy.MM.dd}";
    public string OpenLabel => $"打开《{Title}》的思绪";
}
