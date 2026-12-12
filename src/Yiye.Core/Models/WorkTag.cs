namespace Yiye.Models;

public sealed record WorkTag(string Id, string Name, string Kind);

public sealed record TagSummary(WorkTag Tag, int WorkCount);
