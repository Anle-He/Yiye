namespace Yiye.Models;

public sealed record WorkThoughts(MediaWork Work, string? Origin, IReadOnlyList<ThoughtNote> Notes);
