using System.ComponentModel;
using Yiye.Models;

namespace Yiye.Presentation;

public sealed class ExperienceArchiveCard : INotifyPropertyChanged
{
    private const int PreviewCharacterLimit = 1024;
    private bool _isExpanded;
    public required MediaExperience Experience { get; init; }
    public required int ArchiveNumber { get; init; }

    public string? LatestLabel { get; init; }
    public bool IsExpanded
    {
        get => _isExpanded;
        set
        {
            if (_isExpanded == value) return;
            _isExpanded = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsExpanded)));
        }
    }
    public event PropertyChangedEventHandler? PropertyChanged;

    private DateOnly CompletionDate => Experience.CompletedOn ?? DateOnly.FromDateTime(Experience.CreatedAt.LocalDateTime);
    public string EndDateLabel => CompletionDate.ToString("yyyy.MM.dd");
    public string Heading => LatestLabel ?? $"第 {ArchiveNumber} 次";
    public string AccessibleHeading => $"{Heading} {EndDateLabel}";
    public string? RankValueLabel => Experience.Rank?.ToString("0.0");
    public string? RankLabel => RankValueLabel is { } rank ? $"本次评分 {rank}" : null;
    public bool HasCompleteRating => Experience.HasCompleteRating;
    public bool HasAnyRating => RatedDimensions > 0;
    public string RatingSummary => RankLabel ?? (HasAnyRating ? $"已评 {RatedDimensions}/4 项" : "未评分");
    private int RatedDimensions => (Allure.HasValue ? 1 : 0) + (Immersion.HasValue ? 1 : 0)
        + (Rationality.HasValue ? 1 : 0) + (Illumination.HasValue ? 1 : 0);
    public bool HasNotes => !string.IsNullOrWhiteSpace(Experience.Notes);
    public string Notes => Experience.Notes?.Trim() ?? string.Empty;
    public string NotesPreview
    {
        get
        {
            // The collapsed card shows at most two lines. Keep the full note for the expanded card.
            var notes = Notes;
            if (notes.Length <= PreviewCharacterLimit) return notes;
            var length = char.IsHighSurrogate(notes[PreviewCharacterLimit - 1])
                ? PreviewCharacterLimit - 1
                : PreviewCharacterLimit;
            return string.Concat(notes.AsSpan(0, length), "…");
        }
    }
    public int? Allure => Experience.Allure;
    public int? Immersion => Experience.Immersion;
    public int? Rationality => Experience.Rationality;
    public int? Illumination => Experience.Illumination;
    public string RatingTier => ScorePresentation.Tier(Experience.Rank);
}
