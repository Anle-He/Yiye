using Yiye.Models;

namespace Yiye.Data;

public sealed record McpWorkSummary(
    string Id,
    string Title,
    string? Subtitle,
    string? Author,
    string Kind,
    string Status,
    int CompletedCount,
    double? AggregateRank,
    DateOnly? LatestActivityOn,
    string[] Tags);

public sealed record McpTagSummary(
    string Id,
    string Name,
    string Kind,
    int WorkCount,
    double? AverageRank);

public sealed record McpLibraryCounts(
    int TotalWorks,
    int BookCount,
    int ScreenCount,
    int CompletedWorkCount,
    int CompletedBookCount,
    int CompletedScreenCount,
    int InProgressWorkCount,
    int PlannedWorkCount,
    int CompletedRecordCount,
    int WorksWithThoughtsCount);

public sealed record McpAuthorSummary(string Author, int WorkCount, int RatingCount, double Score);

public sealed record McpLibraryOverview(
    McpLibraryCounts Counts,
    McpWorkSummary[] InProgressWorks,
    McpWorkSummary[] TopBooks,
    McpWorkSummary[] TopScreens,
    McpAuthorSummary[] TopAuthors);

public sealed record McpRecordDetail(
    string RecordId,
    string WorkId,
    string WorkTitle,
    string? WorkSubtitle,
    string? WorkAuthor,
    string WorkKind,
    DateOnly? StartedOn,
    DateOnly? CompletedOn,
    double? Rank,
    int? Allure,
    int? Immersion,
    int? Rationality,
    int? Illumination,
    string? Notes,
    int ProgressEntryCount);

public sealed record McpWorkThoughts(
    McpWorkSummary Work,
    string? Origin,
    IReadOnlyList<ThoughtNote> Notes);

public sealed record McpThoughtHit(
    string WorkId,
    string WorkTitle,
    string? WorkSubtitle,
    string? WorkAuthor,
    string WorkKind,
    string MatchType,
    string? NoteId,
    DateOnly? LoggedOn,
    string? Location,
    string? Content,
    string? Origin,
    int? NoteCount,
    DateTimeOffset UpdatedAt);
