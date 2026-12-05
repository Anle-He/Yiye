using System.ComponentModel;
using Microsoft.Data.Sqlite;
using ModelContextProtocol;
using Yiye.Data;
using Yiye.Models;

namespace Yiye.Mcp;

internal sealed class LibraryTools(Database database, McpLifetime lifetime)
{
    private readonly WorkRepository _works = new(database);
    private readonly ExperienceRepository _experiences = new(database);
    private readonly ThoughtsRepository _thoughts = new(database);

    public Task<Page<WorkSummary>> SearchWorksAsync(
        [Description("Title, subtitle, or author substring.")] string? query = null,
        [Description("book or screen. Omit for both.")] string? kind = null,
        [Description("Number of results, from 1 to 30.")] int limit = 10,
        [Description("Offset from nextOffset, or 0 to start.")] int offset = 0) => ReadAsync(limit, offset, async () =>
    {
        if (kind is not (null or "book" or "screen")) throw new McpException("kind must be book or screen.");
        var works = await _works.SearchWorksAsync(query?.Trim(), kind, limit + 1, offset);
        return ToPage(works, Describe, limit, offset);
    });

    public Task<WorkRecords> ListWorkRecordsAsync(string workId, int limit = 10, int offset = 0) => ReadAsync(limit, offset, async () =>
    {
        var work = await _works.GetWorkAsync(workId) ?? throw new McpException("找不到该作品，请先搜索作品。");
        var records = await _experiences.GetExperiencesAsync(work.Id, limit + 1, offset);
        return new WorkRecords(Describe(work), ToPage(records, static record => new RecordSummary(
            record.Id, record.StartedOn, record.CompletedOn, record.Notes, record.Rank,
            record.Allure, record.Immersion, record.Rationality, record.Illumination, record.ProgressEntryCount), limit, offset));
    });

    public Task<WorkReflections> ListWorkThoughtsAsync(string workId, int limit = 10, int offset = 0) => ReadAsync(limit, offset, async () =>
    {
        var thoughts = await _thoughts.GetRecentWorkThoughtsAsync(workId, limit + 1, offset)
            ?? throw new McpException("找不到该作品，请先搜索作品。");
        return new WorkReflections(Describe(thoughts.Work), thoughts.Origin,
            ToPage(thoughts.Notes, static note => new NoteSummary(note.Id, note.LoggedOn, note.Location, note.Content), limit, offset));
    });

    public Task<Page<HistoricalProgressEntry>> ListRecordProgressAsync(string recordId, int limit = 10, int offset = 0) =>
        ReadAsync(limit, offset, async () => ToPage(await _experiences.GetHistoricalProgressAsync(recordId, limit + 1, offset),
            static entry => entry, limit, offset));

    private async Task<T> ReadAsync<T>(int limit, int offset, Func<Task<T>> query)
    {
        EnsureEnabled();
        if (limit is < 1 or > 30 || offset < 0) throw new McpException("limit must be 1–30 and offset must be nonnegative.");
        if (!File.Exists(database.DatabasePath)) throw new McpException("找不到 Yiye 资料库，请先打开 Yiye。");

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
        if (!lifetime.CanRun()) throw new McpException("请打开一页，在「设置」中确认已开启「允许其他工具查询」。");
    }

    private static WorkSummary Describe(MediaWork work) => new(work.Id, work.Title, work.Subtitle, work.Author,
        work.Kind, work.ExperienceCount, work.AggregateRank, work.LatestActivityOn);

    private static Page<T> ToPage<TRow, T>(IReadOnlyList<TRow> rows, Func<TRow, T> project, int limit, int offset) =>
        new(rows.Take(limit).Select(project).ToArray(), rows.Count > limit ? offset + limit : null);
}

internal sealed record Page<T>(T[] Items, int? NextOffset);
internal sealed record WorkSummary(string Id, string Title, string? Subtitle, string? Author, string Kind, int CompletedCount,
    double? AggregateRank, DateOnly? LatestActivityOn);
internal sealed record RecordSummary(string Id, DateOnly? StartedOn, DateOnly? CompletedOn, string? Notes, double? Rank,
    int? Allure, int? Immersion, int? Rationality, int? Illumination, int ProgressEntryCount);
internal sealed record NoteSummary(string Id, DateOnly LoggedOn, string? Location, string Content);
internal sealed record WorkRecords(WorkSummary Work, Page<RecordSummary> Records);
internal sealed record WorkReflections(WorkSummary Work, string? Origin, Page<NoteSummary> Notes);
