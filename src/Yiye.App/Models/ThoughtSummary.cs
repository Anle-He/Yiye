namespace Yiye.Models;

public sealed record ThoughtSummary(MediaWork Work, string? Origin, string? LatestNote, int NoteCount, DateTimeOffset UpdatedAt);
