using System.ComponentModel;
using System.Globalization;
using Microsoft.Data.Sqlite;
using ModelContextProtocol;
using Yiye.Data;
using Yiye.Models;

namespace Yiye.Mcp;

internal sealed class LibraryTools(Database database, McpLifetime lifetime)
{
    private const int MaxPageLimit = 50;

    private readonly McpLibraryQueries _queries = new(database);
    private readonly ExperienceRepository _experiences = new(database);

    public Task<McpLibraryOverview> GetLibraryOverviewAsync(
        [Description("Number of top rated authors to include, from 1 to 20.")] int authorLimit = 8,
        [Description("Number of top rated books and screens to include, from 1 to 20.")] int topWorksLimit = 5) =>
        ReadAsync(() =>
        {
            if (authorLimit is < 1 or > 20 || topWorksLimit is < 1 or > 20)
                throw new McpException("authorLimit 和 topWorksLimit 必须在 1 到 20 之间。");

            return _queries.GetOverviewAsync(authorLimit, topWorksLimit);
        });

    public Task<Page<WorkSummary>> SearchWorksAsync(
        [Description("Title, subtitle, or author substring.")] string? query = null,
        [Description("book or screen. Omit for both.")] string? kind = null,
        [Description("planned, in_progress, or completed. Omit for all.")] string? status = null,
        [Description("Include works with a completion on or after this date (YYYY-MM-DD).")] string? completedFrom = null,
        [Description("Include works with a completion on or before this date (YYYY-MM-DD).")] string? completedTo = null,
        [Description("Minimum aggregate rank, from 0 to 3.9.")] double? minRank = null,
        [Description("Sort order: recent (default), rating, or title.")] string? sort = null,
        [Description("Exact tag name filter (case-insensitive). Omit for all.")] string? tag = null,
        [Description("Number of results, from 1 to 50.")] int limit = 10,
        [Description("Offset from nextOffset, or 0 to start.")] int offset = 0) =>
        ReadPageAsync(limit, offset, async () =>
        {
            ValidateKind(kind);
            if (status is not (null or "planned" or "in_progress" or "completed"))
                throw new McpException("status 只能是 planned、in_progress 或 completed。");
            if (sort is not (null or "recent" or "rating" or "title"))
                throw new McpException("sort 只能是 recent、rating 或 title。");
            ValidateMinRank(minRank);
            var (from, to) = ParseDateRange(completedFrom, completedTo);

            var works = await _queries.SearchWorksAsync(
                query?.Trim(), kind, status, from, to, minRank, sort, limit + 1, offset, tag);
            return ToPage(works, Describe, limit, offset);
        });

    public Task<Page<McpTagSummary>> ListTagsAsync(
        [Description("book or screen. Omit for both.")] string? kind = null,
        [Description("Number of tags, from 1 to 50.")] int limit = 20,
        [Description("Offset from nextOffset, or 0 to start.")] int offset = 0) =>
        ReadPageAsync(limit, offset, async () =>
        {
            ValidateKind(kind);
            var tags = await _queries.ListTagsAsync(kind, limit + 1, offset);
            return ToPage(tags, static tag => tag, limit, offset);
        });

    public Task<Page<McpRecordDetail>> SearchRecordsAsync(
        [Description("Substring matched against record notes, work title, subtitle, or author.")] string? query = null,
        [Description("book or screen. Omit for both.")] string? kind = null,
        [Description("true for completed records only, false for unfinished records only, omit for both.")] bool? completedOnly = null,
        [Description("Completed on or after this date (YYYY-MM-DD).")] string? completedFrom = null,
        [Description("Completed on or before this date (YYYY-MM-DD).")] string? completedTo = null,
        [Description("Minimum single-record rank, from 0 to 3.9.")] double? minRank = null,
        [Description("Number of results, from 1 to 50.")] int limit = 10,
        [Description("Offset from nextOffset, or 0 to start.")] int offset = 0) =>
        ReadPageAsync(limit, offset, async () =>
        {
            ValidateKind(kind);
            ValidateMinRank(minRank);
            var (from, to) = ParseDateRange(completedFrom, completedTo);

            var records = await _queries.SearchRecordsAsync(
                query?.Trim(), kind, completedOnly, from, to, minRank, limit + 1, offset);
            return ToPage(records, static record => record, limit, offset);
        });

    public Task<Page<McpThoughtHit>> SearchThoughtsAsync(
        [Description("Substring matched against thought notes, location, origin, or work metadata. Omit with dates to list recent works with thoughts.")] string? query = null,
        [Description("book or screen. Omit for both.")] string? kind = null,
        [Description("Include thought notes logged on or after this date (YYYY-MM-DD).")] string? loggedFrom = null,
        [Description("Include thought notes logged on or before this date (YYYY-MM-DD).")] string? loggedTo = null,
        [Description("Number of results, from 1 to 50.")] int limit = 10,
        [Description("Offset from nextOffset, or 0 to start.")] int offset = 0) =>
        ReadPageAsync(limit, offset, async () =>
        {
            ValidateKind(kind);
            var (from, to) = ParseDateRange(loggedFrom, loggedTo);

            var thoughts = await _queries.SearchThoughtsAsync(query?.Trim(), kind, from, to, limit + 1, offset);
            return ToPage(thoughts, static hit => hit, limit, offset);
        });

    public Task<WorkRecords> ListWorkRecordsAsync(
        [Description("Work ID from search_works or get_library_overview.")] string workId,
        [Description("Number of records, from 1 to 50.")] int limit = 10,
        [Description("Offset from nextOffset, or 0 to start.")] int offset = 0) =>
        ReadPageAsync(limit, offset, async () =>
        {
            var work = await _queries.GetWorkSummaryAsync(workId)
                ?? throw new McpException("找不到该作品，请先搜索作品。");
            var records = await _experiences.GetExperiencesAsync(work.Id, limit + 1, offset);
            return new WorkRecords(Describe(work), ToPage(records, static record => new RecordSummary(
                record.Id, record.StartedOn, record.CompletedOn, record.Notes, record.Rank,
                record.Allure, record.Immersion, record.Rationality, record.Illumination, record.ProgressEntryCount), limit, offset));
        });

    public Task<WorkReflections> ListWorkThoughtsAsync(
        [Description("Work ID from search_works or search_thoughts.")] string workId,
        [Description("Number of thought notes, from 1 to 50.")] int limit = 10,
        [Description("Offset from nextOffset, or 0 to start.")] int offset = 0) =>
        ReadPageAsync(limit, offset, async () =>
        {
            var thoughts = await _queries.GetWorkThoughtsAsync(workId, limit + 1, offset)
                ?? throw new McpException("找不到该作品，请先搜索作品。");
            return new WorkReflections(Describe(thoughts.Work), thoughts.Origin,
                ToPage(thoughts.Notes, static note => new NoteSummary(note.Id, note.LoggedOn, note.Location, note.Content), limit, offset));
        });

    public Task<Page<HistoricalProgressEntry>> ListRecordProgressAsync(
        [Description("Record ID from list_work_records or search_records.")] string recordId,
        [Description("Number of entries, from 1 to 50.")] int limit = 10,
        [Description("Offset from nextOffset, or 0 to start.")] int offset = 0) =>
        ReadPageAsync(limit, offset, async () =>
        {
            if (!await _queries.RecordExistsAsync(recordId))
                throw new McpException("找不到该阅读或观看记录，请先查询作品记录。");

            return ToPage(await _experiences.GetHistoricalProgressAsync(recordId, limit + 1, offset),
                static entry => entry, limit, offset);
        });

    private Task<T> ReadPageAsync<T>(int limit, int offset, Func<Task<T>> query) =>
        ReadAsync(() =>
        {
            if (limit is < 1 or > MaxPageLimit || offset < 0)
                throw new McpException($"limit 必须在 1 到 {MaxPageLimit} 之间，offset 不能为负数。");

            return query();
        });

    private async Task<T> ReadAsync<T>(Func<Task<T>> query)
    {
        EnsureEnabled();
        if (!File.Exists(database.DatabasePath))
            throw new McpException("找不到 Yiye 资料库，请先打开一页。");

        try
        {
            var result = await query();
            EnsureEnabled();
            return result;
        }
        catch (SqliteException exception) when (exception.SqliteErrorCode is 5 or 6)
        {
            throw new McpException("Yiye 资料库正在忙，请稍后重试。");
        }
        catch (SqliteException)
        {
            throw new McpException("无法读取 Yiye 资料库，请先用当前版本的 Yiye 打开资料库。");
        }
    }

    private void EnsureEnabled()
    {
        switch (lifetime.CheckAvailability())
        {
            case McpAvailability.Ready:
                return;
            case McpAvailability.Disabled:
                throw new McpException("请打开一页，在「设置」中确认已开启「允许其他工具查询」。");
            case McpAvailability.DesktopNotRunning:
                throw new McpException("请先打开一页，或在「设置」中开启「关闭一页后仍允许查询」。");
        }
    }

    private static void ValidateKind(string? kind)
    {
        if (kind is not (null or "book" or "screen"))
            throw new McpException("kind 只能是 book 或 screen。");
    }

    private static void ValidateMinRank(double? minRank)
    {
        if (minRank is < 0 or > RatingScale.RankMaximum)
            throw new McpException($"minRank 必须在 0 到 {RatingScale.RankMaximum:0.0} 之间。");
    }

    private static (DateOnly? From, DateOnly? To) ParseDateRange(string? fromText, string? toText)
    {
        var from = ParseOptionalDate(fromText);
        var to = ParseOptionalDate(toText);
        if (from.HasValue && to.HasValue && from.Value > to.Value)
            throw new McpException("起始日期不能晚于结束日期。");
        return (from, to);
    }

    private static DateOnly? ParseOptionalDate(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        if (!DateOnly.TryParseExact(text.Trim(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date))
            throw new McpException("日期格式须为 YYYY-MM-DD。");
        return date;
    }

    private static WorkSummary Describe(McpWorkSummary work) => new(
        work.Id, work.Title, work.Subtitle, work.Author, work.Kind, work.Status,
        work.CompletedCount, work.AggregateRank, work.LatestActivityOn, work.Tags);

    private static Page<T> ToPage<TRow, T>(IReadOnlyList<TRow> rows, Func<TRow, T> project, int limit, int offset) =>
        new(rows.Take(limit).Select(project).ToArray(), rows.Count > limit ? offset + limit : null);
}

internal sealed record Page<T>(T[] Items, int? NextOffset);
internal sealed record WorkSummary(string Id, string Title, string? Subtitle, string? Author, string Kind, string? Status,
    int CompletedCount, double? AggregateRank, DateOnly? LatestActivityOn, string[] Tags);
internal sealed record RecordSummary(string Id, DateOnly? StartedOn, DateOnly? CompletedOn, string? Notes, double? Rank,
    int? Allure, int? Immersion, int? Rationality, int? Illumination, int ProgressEntryCount);
internal sealed record NoteSummary(string Id, DateOnly LoggedOn, string? Location, string Content);
internal sealed record WorkRecords(WorkSummary Work, Page<RecordSummary> Records);
internal sealed record WorkReflections(WorkSummary Work, string? Origin, Page<NoteSummary> Notes);
