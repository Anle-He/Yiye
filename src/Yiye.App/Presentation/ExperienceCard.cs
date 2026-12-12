using Yiye.Models;

namespace Yiye.Presentation;

public sealed class ExperienceCard(MediaExperience value)
{
    public MediaExperience Value { get; } = value;
    public string Id => Value.Id;
    public string? Notes => Value.Notes;
    public bool HasNotes => !string.IsNullOrWhiteSpace(Notes);
    public string DateRangeLabel => (Value.StartedOn, Value.CompletedOn) switch
    {
        ({ } started, { } completed) when started == completed => started.ToString("yyyy-MM-dd"),
        ({ } started, { } completed) => $"{started:yyyy-MM-dd} — {completed:yyyy-MM-dd}",
        ({ } started, null) => $"始于 {started:yyyy-MM-dd}",
        (null, { } completed) => $"结束于 {completed:yyyy-MM-dd}",
        _ => $"记录于 {Value.CreatedAt.LocalDateTime:yyyy-MM-dd}"
    };
}
