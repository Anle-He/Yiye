namespace Yiye.Models;

public sealed class ThoughtNote
{
    public string Id { get; init; } = Guid.NewGuid().ToString("N");
    public required string WorkId { get; init; }
    public required string Content { get; init; }
    public string? Location { get; init; }
    public DateOnly LoggedOn { get; init; } = DateOnly.FromDateTime(DateTime.Today);
    public DateTimeOffset CreatedAt { get; init; } = DateTimeOffset.Now;
    public DateTimeOffset UpdatedAt { get; init; } = DateTimeOffset.Now;
}
