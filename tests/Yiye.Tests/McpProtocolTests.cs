using System.Diagnostics;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using Yiye.Data;
using Yiye.Models;

namespace Yiye.Tests;

public sealed class McpProtocolTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task LocalServerReadsSelectedRecordsAndHonorsTheDesktopLifetime(bool allowBackground)
    {
        await using var fixture = await TempDatabase.CreateAsync();
        var work = new MediaWork { Title = "海边的书", Subtitle = "旧版 Å%_", Author = "走读者", Kind = "book" };
        var secondWork = new MediaWork { Title = "Å%_ 附卷", Kind = "book", CreatedAt = new DateTimeOffset(2026, 11, 1, 0, 0, 0, TimeSpan.Zero) };
        var screen = new MediaWork { Title = "Å%_ 纪录片", Kind = "screen" };
        var record = new MediaExperience { WorkId = work.Id, CompletedOn = new DateOnly(2026, 11, 20), Notes = "读完的感想" };
        await fixture.Works.AddWorkAsync(work);
        if (!allowBackground)
        {
            await fixture.Works.AddWorkAsync(secondWork);
            await fixture.Works.AddWorkAsync(screen);
            await fixture.Experiences.AddExperienceAsync(record);
            await fixture.Experiences.AddExperienceAsync(new MediaExperience
            {
                WorkId = work.Id, CompletedOn = new DateOnly(2026, 11, 18), Notes = "上次的感想"
            });
            await fixture.SeedHistoricalProgressAsync(record.Id, new DateOnly(2026, 11, 19));
            await fixture.SeedHistoricalProgressAsync(record.Id, new DateOnly(2026, 11, 17));
            var thoughts = new ThoughtsRepository(fixture.Database);
            await thoughts.SaveOriginAsync(work.Id, "为什么开始读");
            await thoughts.AddNoteAsync(new ThoughtNote { WorkId = work.Id, Content = "途中随记", Location = "第 3 章", LoggedOn = new DateOnly(2026, 11, 19) });
            await thoughts.AddNoteAsync(new ThoughtNote { WorkId = work.Id, Content = "较早的随记", LoggedOn = new DateOnly(2026, 11, 17) });
        }

        var access = new McpAccess(fixture.Database.DatabasePath);
        Assert.False(access.IsEnabled);
        Assert.False(access.AllowsBackground);
        access.SetEnabled(true);
        access.SetAllowsBackground(allowBackground);
        using var desktop = access.RegisterDesktop();

        await using var session = await McpClientSession.StartAsync(fixture.Database.DatabasePath);
        if (!allowBackground)
        {
            var list = await session.RequestAsync("tools/list");
            var tools = list.GetProperty("tools").EnumerateArray().ToArray();
            Assert.Equal(8, tools.Length);
            Assert.All(tools, tool => Assert.True(tool.GetProperty("annotations").GetProperty("readOnlyHint").GetBoolean()));

            var match = Assert.Single(McpClientSession.Data(await session.CallAsync("search_works", new { query = "走读者", kind = "book", limit = 1 }))
                .GetProperty("items").EnumerateArray());
            Assert.Equal(work.Id, match.GetProperty("id").GetString());
            Assert.Equal("completed", match.GetProperty("status").GetString());
            Assert.Equal("2026-11-20", match.GetProperty("latestActivityOn").GetString());
            Assert.False(match.TryGetProperty("primaryCoverPath", out _));

            const string search = "  å%_  ";
            var firstWorkPage = McpClientSession.Data(await session.CallAsync("search_works", new { query = search, kind = "book", limit = 1 }));
            var cursor = firstWorkPage.GetProperty("nextOffset").GetInt32();
            Assert.Equal(1, cursor);
            Assert.Equal(work.Id, Assert.Single(firstWorkPage.GetProperty("items").EnumerateArray()).GetProperty("id").GetString());
            var lastWorkPage = McpClientSession.Data(await session.CallAsync("search_works", new { query = search, kind = "book", limit = 1, offset = cursor }));
            Assert.Equal(secondWork.Id, Assert.Single(lastWorkPage.GetProperty("items").EnumerateArray()).GetProperty("id").GetString());
            Assert.False(lastWorkPage.TryGetProperty("nextOffset", out var nextPage) && nextPage.ValueKind != JsonValueKind.Null);

            var records = McpClientSession.Data(await session.CallAsync("list_work_records", new { workId = work.Id, limit = 1 })).GetProperty("records");
            var latestRecord = Assert.Single(records.GetProperty("items").EnumerateArray());
            Assert.Equal("读完的感想", latestRecord.GetProperty("notes").GetString());
            Assert.Equal(2, latestRecord.GetProperty("progressEntryCount").GetInt32());
            var moreRecords = McpClientSession.Data(await session.CallAsync("list_work_records", new { workId = work.Id, limit = 1, offset = records.GetProperty("nextOffset").GetInt32() }))
                .GetProperty("records");
            Assert.Equal("上次的感想", Assert.Single(moreRecords.GetProperty("items").EnumerateArray()).GetProperty("notes").GetString());

            var reflections = McpClientSession.Data(await session.CallAsync("list_work_thoughts", new { workId = work.Id, limit = 1 }));
            var notes = reflections.GetProperty("notes");
            Assert.Equal("为什么开始读", reflections.GetProperty("origin").GetString());
            Assert.Equal("途中随记", Assert.Single(notes.GetProperty("items").EnumerateArray()).GetProperty("content").GetString());
            var moreNotes = McpClientSession.Data(await session.CallAsync("list_work_thoughts", new { workId = work.Id, limit = 1, offset = notes.GetProperty("nextOffset").GetInt32() }))
                .GetProperty("notes");
            Assert.Equal("较早的随记", Assert.Single(moreNotes.GetProperty("items").EnumerateArray()).GetProperty("content").GetString());

            var progress = McpClientSession.Data(await session.CallAsync("list_record_progress", new { recordId = record.Id, limit = 1 }));
            Assert.Equal("2026-11-17", Assert.Single(progress.GetProperty("items").EnumerateArray()).GetProperty("loggedOn").GetString());
            var moreProgress = McpClientSession.Data(await session.CallAsync("list_record_progress", new { recordId = record.Id, limit = 1, offset = progress.GetProperty("nextOffset").GetInt32() }));
            Assert.Equal("2026-11-19", Assert.Single(moreProgress.GetProperty("items").EnumerateArray()).GetProperty("loggedOn").GetString());
            Assert.True((await session.CallAsync("list_record_progress", new { recordId = "missing-record-id" })).GetProperty("isError").GetBoolean());
            Assert.True((await session.CallAsync("search_works", new { limit = 0 })).GetProperty("isError").GetBoolean());
        }

        desktop.Dispose();
        if (allowBackground)
        {
            await Task.Delay(500);
            var backgroundMatch = Assert.Single(McpClientSession.Data(await session.CallAsync("search_works", new { query = "海边" }))
                .GetProperty("items").EnumerateArray());
            Assert.Equal(work.Id, backgroundMatch.GetProperty("id").GetString());
            access.SetEnabled(false);
        }
        await session.WaitForCleanExitAsync();

        if (allowBackground) return;

        await using var connection = await new SqliteConnectionFactory(Database.OpenReadOnly(fixture.Database.DatabasePath)).OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = "DELETE FROM works;";
        Assert.Equal(8, (await Assert.ThrowsAsync<SqliteException>(() => command.ExecuteNonQueryAsync())).SqliteErrorCode);
    }

    [Fact]
    public async Task OverviewAndFilteredSearchesReturnCompactResults()
    {
        await using var fixture = await TempDatabase.CreateAsync();
        var completedBook = new MediaWork { Title = "星辰之书", Author = "林远", Kind = "book" };
        var readingBook = new MediaWork { Title = "未完之卷", Author = "林远", Kind = "book" };
        var plannedFilm = new MediaWork { Title = "待看电影", Kind = "screen" };
        var topFilm = new MediaWork { Title = "光影之城", Kind = "screen" };
        foreach (var item in new[] { completedBook, readingBook, plannedFilm, topFilm })
            await fixture.Works.AddWorkAsync(item);

        await fixture.Experiences.AddExperienceAsync(new MediaExperience
        {
            WorkId = completedBook.Id, StartedOn = new DateOnly(2026, 1, 1), CompletedOn = new DateOnly(2026, 2, 10),
            Allure = 3, Immersion = 5, Rationality = 4, Illumination = 5, Notes = "结构精妙的科幻"
        });
        await fixture.Experiences.AddExperienceAsync(new MediaExperience
        {
            WorkId = readingBook.Id, StartedOn = new DateOnly(2026, 3, 1), Notes = "正在读前半部分"
        });
        await fixture.Experiences.AddExperienceAsync(new MediaExperience
        {
            WorkId = topFilm.Id, CompletedOn = new DateOnly(2026, 4, 5),
            Allure = 2, Immersion = 4, Rationality = 4, Illumination = 4, Notes = "摄影很克制"
        });

        var thoughts = new ThoughtsRepository(fixture.Database);
        await thoughts.SaveOriginAsync(completedBook.Id, "因为朋友推荐科幻主题");
        var tags = new TagRepository(fixture.Database);
        await tags.AttachAsync(completedBook.Id, "硬科幻");
        await tags.AttachAsync(completedBook.Id, "会重读");
        await tags.AttachAsync(topFilm.Id, "硬科幻");
        await thoughts.AddNoteAsync(new ThoughtNote
        {
            WorkId = completedBook.Id, Content = "第三章讨论了时间悖论", Location = "第 3 章", LoggedOn = new DateOnly(2026, 1, 20)
        });
        await thoughts.AddNoteAsync(new ThoughtNote
        {
            WorkId = readingBook.Id, Content = "开篇节奏很好", LoggedOn = new DateOnly(2026, 3, 2)
        });

        var access = new McpAccess(fixture.Database.DatabasePath);
        access.SetEnabled(true);
        access.SetAllowsBackground(true);

        await using var session = await McpClientSession.StartAsync(fixture.Database.DatabasePath);

        var overview = McpClientSession.Data(await session.CallAsync("get_library_overview", new { }));
        var counts = overview.GetProperty("counts");
        Assert.Equal(4, counts.GetProperty("totalWorks").GetInt32());
        Assert.Equal(2, counts.GetProperty("bookCount").GetInt32());
        Assert.Equal(2, counts.GetProperty("screenCount").GetInt32());
        Assert.Equal(2, counts.GetProperty("completedWorkCount").GetInt32());
        Assert.Equal(1, counts.GetProperty("completedBookCount").GetInt32());
        Assert.Equal(1, counts.GetProperty("completedScreenCount").GetInt32());
        Assert.Equal(1, counts.GetProperty("inProgressWorkCount").GetInt32());
        Assert.Equal(1, counts.GetProperty("plannedWorkCount").GetInt32());
        Assert.Equal(2, counts.GetProperty("completedRecordCount").GetInt32());
        Assert.Equal(2, counts.GetProperty("worksWithThoughtsCount").GetInt32());
        Assert.Equal(readingBook.Id, Assert.Single(overview.GetProperty("inProgressWorks").EnumerateArray()).GetProperty("id").GetString());
        Assert.Equal(completedBook.Id, Assert.Single(overview.GetProperty("topBooks").EnumerateArray()).GetProperty("id").GetString());
        var topAuthor = Assert.Single(overview.GetProperty("topAuthors").EnumerateArray());
        Assert.Equal("林远", topAuthor.GetProperty("author").GetString());
        Assert.Equal(4.7, topAuthor.GetProperty("score").GetDouble());

        var inProgressOnly = McpClientSession.Data(await session.CallAsync("search_works", new { status = "in_progress" }))
            .GetProperty("items").EnumerateArray().ToArray();
        Assert.Single(inProgressOnly);
        Assert.Equal(readingBook.Id, inProgressOnly[0].GetProperty("id").GetString());

        var ratedWorks = McpClientSession.Data(await session.CallAsync("search_works", new { minRank = 3.5, sort = "rating" }))
            .GetProperty("items").EnumerateArray().ToArray();
        Assert.Single(ratedWorks);
        Assert.Equal(completedBook.Id, ratedWorks[0].GetProperty("id").GetString());
        Assert.Equal(2, ratedWorks[0].GetProperty("tags").GetArrayLength());

        var taggedBooks = McpClientSession.Data(await session.CallAsync("search_works", new { kind = "book", tag = "#硬科幻" }))
            .GetProperty("items").EnumerateArray().ToArray();
        Assert.Single(taggedBooks);
        Assert.Equal(completedBook.Id, taggedBooks[0].GetProperty("id").GetString());

        var bookTags = McpClientSession.Data(await session.CallAsync("list_tags", new { kind = "book" }))
            .GetProperty("items").EnumerateArray().ToArray();
        Assert.Equal(2, bookTags.Length);
        Assert.Contains(bookTags, item => item.GetProperty("name").GetString() == "硬科幻" && item.GetProperty("workCount").GetInt32() == 1);

        var febCompleted = McpClientSession.Data(await session.CallAsync("search_works", new { completedFrom = "2026-02-01", completedTo = "2026-02-28" }))
            .GetProperty("items").EnumerateArray().ToArray();
        Assert.Single(febCompleted);
        Assert.Equal(completedBook.Id, febCompleted[0].GetProperty("id").GetString());

        var recordSearch = McpClientSession.Data(await session.CallAsync("search_records", new { query = "科幻", completedOnly = true }))
            .GetProperty("items").EnumerateArray().ToArray();
        Assert.Single(recordSearch);
        Assert.Equal(completedBook.Id, recordSearch[0].GetProperty("workId").GetString());
        Assert.Equal("结构精妙的科幻", recordSearch[0].GetProperty("notes").GetString());

        var unfinishedRecords = McpClientSession.Data(await session.CallAsync("search_records", new { completedOnly = false }))
            .GetProperty("items").EnumerateArray().ToArray();
        Assert.Single(unfinishedRecords);
        Assert.Equal(readingBook.Id, unfinishedRecords[0].GetProperty("workId").GetString());

        var thoughtSummaries = McpClientSession.Data(await session.CallAsync("search_thoughts", new { }))
            .GetProperty("items").EnumerateArray().ToArray();
        Assert.Equal(2, thoughtSummaries.Length);
        Assert.All(thoughtSummaries, item => Assert.Equal("summary", item.GetProperty("matchType").GetString()));

        var thoughtTitleHits = McpClientSession.Data(await session.CallAsync("search_thoughts", new { query = "星辰" }))
            .GetProperty("items").EnumerateArray().ToArray();
        Assert.Equal(2, thoughtTitleHits.Length);
        Assert.Contains(thoughtTitleHits, item => item.GetProperty("matchType").GetString() == "origin");
        Assert.Contains(thoughtTitleHits, item => item.GetProperty("matchType").GetString() == "note" &&
                                                 item.GetProperty("content").GetString() == "第三章讨论了时间悖论");

        var thoughtContentHit = Assert.Single(McpClientSession.Data(await session.CallAsync("search_thoughts", new { query = "时间悖论" }))
            .GetProperty("items").EnumerateArray());
        Assert.Equal("note", thoughtContentHit.GetProperty("matchType").GetString());

        var thoughtOriginHit = Assert.Single(McpClientSession.Data(await session.CallAsync("search_thoughts", new { query = "推荐科幻" }))
            .GetProperty("items").EnumerateArray());
        Assert.Equal("origin", thoughtOriginHit.GetProperty("matchType").GetString());

        var januaryNotes = McpClientSession.Data(await session.CallAsync("search_thoughts", new { loggedFrom = "2026-01-01", loggedTo = "2026-01-31" }))
            .GetProperty("items").EnumerateArray().ToArray();
        Assert.Single(januaryNotes);
        Assert.Equal("第 3 章", januaryNotes[0].GetProperty("location").GetString());

        Assert.True((await session.CallAsync("search_works", new { status = "unknown" })).GetProperty("isError").GetBoolean());
        Assert.True((await session.CallAsync("search_works", new { completedFrom = "2026-05-01", completedTo = "2026-04-01" })).GetProperty("isError").GetBoolean());
        Assert.True((await session.CallAsync("search_records", new { completedFrom = "not-a-date" })).GetProperty("isError").GetBoolean());

        access.SetEnabled(false);
        await session.WaitForCleanExitAsync();
    }

    [Fact]
    public async Task StandbyServerInitializesBeforeDesktopOpensAndSurvivesDesktopSessionRefresh()
    {
        await using var fixture = await TempDatabase.CreateAsync();
        await fixture.Works.AddWorkAsync(new MediaWork { Title = "待机测试", Kind = "book" });
        var access = new McpAccess(fixture.Database.DatabasePath);

        await using var session = await McpClientSession.StartAsync(fixture.Database.DatabasePath);
        var list = await session.RequestAsync("tools/list");
        Assert.Equal(8, list.GetProperty("tools").EnumerateArray().Count());

        var disabledCall = await session.CallAsync("get_library_overview", new { });
        Assert.True(disabledCall.GetProperty("isError").GetBoolean());

        access.SetEnabled(true);
        var noDesktopCall = await session.CallAsync("get_library_overview", new { });
        Assert.True(noDesktopCall.GetProperty("isError").GetBoolean());

        var desktop1 = access.RegisterDesktop();
        var activeCall = await session.CallAsync("get_library_overview", new { });
        Assert.False(activeCall.TryGetProperty("isError", out var isError) && isError.GetBoolean());
        Assert.Equal(1, McpClientSession.Data(activeCall).GetProperty("counts").GetProperty("totalWorks").GetInt32());

        // Simulate another desktop registration updating the session timestamp before the previous handle closes.
        await Task.Delay(20);
        using var desktop2 = access.RegisterDesktop();
        desktop1.Dispose();
        await Task.Delay(550);

        var afterRefreshCall = await session.CallAsync("search_works", new { query = "待机" });
        Assert.False(afterRefreshCall.TryGetProperty("isError", out var refreshError) && refreshError.GetBoolean());
        Assert.Single(McpClientSession.Data(afterRefreshCall).GetProperty("items").EnumerateArray());

        desktop2.Dispose();
        await session.WaitForCleanExitAsync();
    }

    private sealed class McpClientSession : IAsyncDisposable
    {
        private readonly Process _process;
        private readonly Task<string> _standardError;
        private readonly CancellationTokenSource _timeout = new(TimeSpan.FromSeconds(20));
        private int _id;

        private McpClientSession(Process process, Task<string> standardError)
        {
            _process = process;
            _standardError = standardError;
        }

        public static async Task<McpClientSession> StartAsync(string databasePath)
        {
            var startInfo = new ProcessStartInfo(Path.Combine(AppContext.BaseDirectory, "Yiye.Mcp.exe"))
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            };
            startInfo.ArgumentList.Add("--database");
            startInfo.ArgumentList.Add(databasePath);

            var process = Process.Start(startInfo) ?? throw new InvalidOperationException("Yiye MCP failed to start.");
            var session = new McpClientSession(process, process.StandardError.ReadToEndAsync());
            try
            {
                await session.RequestAsync("initialize", new
                {
                    protocolVersion = "2025-11-25",
                    capabilities = new { },
                    clientInfo = new { name = "yiye-tests", version = "1" }
                });
                await process.StandardInput.WriteLineAsync("""{"jsonrpc":"2.0","method":"notifications/initialized"}""");
                return session;
            }
            catch
            {
                await session.DisposeAsync();
                throw;
            }
        }

        public async Task<JsonElement> RequestAsync(string method, object? parameters = null)
        {
            var request = new Dictionary<string, object?> { ["jsonrpc"] = "2.0", ["id"] = ++_id, ["method"] = method };
            if (parameters is not null) request["params"] = parameters;
            await _process.StandardInput.WriteLineAsync(JsonSerializer.Serialize(request));
            var response = await _process.StandardOutput.ReadLineAsync(_timeout.Token);
            Assert.True(response is not null, response is null ? await _standardError : null);
            using var document = JsonDocument.Parse(response!);
            Assert.Equal(_id, document.RootElement.GetProperty("id").GetInt32());
            Assert.False(document.RootElement.TryGetProperty("error", out _), response);
            return document.RootElement.GetProperty("result").Clone();
        }

        public Task<JsonElement> CallAsync(string name, object arguments) => RequestAsync("tools/call", new { name, arguments });

        public static JsonElement Data(JsonElement response) => response.GetProperty("structuredContent");

        public async Task WaitForCleanExitAsync()
        {
            await _process.WaitForExitAsync(_timeout.Token);
            Assert.Equal(0, _process.ExitCode);
        }

        public async ValueTask DisposeAsync()
        {
            try
            {
                if (!_process.HasExited)
                {
                    _process.Kill();
                    await _process.WaitForExitAsync();
                }
            }
            finally
            {
                _timeout.Dispose();
                _process.Dispose();
            }
        }
    }
}
