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
        var startInfo = new ProcessStartInfo(Path.Combine(AppContext.BaseDirectory, "Yiye.Mcp.exe"))
        {
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true
        };
        startInfo.ArgumentList.Add("--database");
        startInfo.ArgumentList.Add(fixture.Database.DatabasePath);
        using var process = Process.Start(startInfo) ?? throw new InvalidOperationException("Yiye MCP failed to start.");
        var standardError = process.StandardError.ReadToEndAsync();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        var id = 0;

        async Task<JsonElement> Request(string method, object? parameters = null)
        {
            var request = new Dictionary<string, object?> { ["jsonrpc"] = "2.0", ["id"] = ++id, ["method"] = method };
            if (parameters is not null) request["params"] = parameters;
            await process.StandardInput.WriteLineAsync(JsonSerializer.Serialize(request));
            var response = await process.StandardOutput.ReadLineAsync(timeout.Token);
            Assert.True(response is not null, response is null ? await standardError : null);
            using var document = JsonDocument.Parse(response!);
            Assert.Equal(id, document.RootElement.GetProperty("id").GetInt32());
            Assert.False(document.RootElement.TryGetProperty("error", out _), response);
            return document.RootElement.GetProperty("result").Clone();
        }

        Task<JsonElement> Call(string name, object arguments) => Request("tools/call", new { name, arguments });
        static JsonElement Data(JsonElement response) => response.GetProperty("structuredContent");

        try
        {
            await Request("initialize", new
            {
                protocolVersion = "2025-11-25", capabilities = new { }, clientInfo = new { name = "yiye-tests", version = "1" }
            });
            await process.StandardInput.WriteLineAsync("""{"jsonrpc":"2.0","method":"notifications/initialized"}""");
            if (!allowBackground)
            {
                var list = await Request("tools/list");
                var tools = list.GetProperty("tools").EnumerateArray().ToArray();
                Assert.Equal(4, tools.Length);
                Assert.All(tools, tool => Assert.True(tool.GetProperty("annotations").GetProperty("readOnlyHint").GetBoolean()));
                var match = Assert.Single(Data(await Call("search_works", new { query = "走读者", kind = "book", limit = 1 }))
                    .GetProperty("items").EnumerateArray());
                Assert.Equal(work.Id, match.GetProperty("id").GetString());
                Assert.Equal("2026-11-20", match.GetProperty("latestActivityOn").GetString());
                Assert.False(match.TryGetProperty("primaryCoverPath", out _));
                const string search = "  å%_  ";
                var firstWorkPage = Data(await Call("search_works", new { query = search, kind = "book", limit = 1 }));
                var cursor = firstWorkPage.GetProperty("nextOffset").GetInt32();
                Assert.Equal(1, cursor);
                Assert.Equal(work.Id, Assert.Single(firstWorkPage.GetProperty("items").EnumerateArray()).GetProperty("id").GetString());
                var lastWorkPage = Data(await Call("search_works", new { query = search, kind = "book", limit = 1, offset = cursor }));
                Assert.Equal(secondWork.Id, Assert.Single(lastWorkPage.GetProperty("items").EnumerateArray()).GetProperty("id").GetString());
                Assert.False(lastWorkPage.TryGetProperty("nextOffset", out var nextPage) && nextPage.ValueKind != JsonValueKind.Null);

                var records = Data(await Call("list_work_records", new { workId = work.Id, limit = 1 })).GetProperty("records");
                var latestRecord = Assert.Single(records.GetProperty("items").EnumerateArray());
                Assert.Equal("读完的感想", latestRecord.GetProperty("notes").GetString());
                Assert.Equal(2, latestRecord.GetProperty("progressEntryCount").GetInt32());
                var moreRecords = Data(await Call("list_work_records", new { workId = work.Id, limit = 1, offset = records.GetProperty("nextOffset").GetInt32() }))
                    .GetProperty("records");
                Assert.Equal("上次的感想", Assert.Single(moreRecords.GetProperty("items").EnumerateArray()).GetProperty("notes").GetString());

                var reflections = Data(await Call("list_work_thoughts", new { workId = work.Id, limit = 1 }));
                var notes = reflections.GetProperty("notes");
                Assert.Equal("为什么开始读", reflections.GetProperty("origin").GetString());
                Assert.Equal("途中随记", Assert.Single(notes.GetProperty("items").EnumerateArray()).GetProperty("content").GetString());
                var moreNotes = Data(await Call("list_work_thoughts", new { workId = work.Id, limit = 1, offset = notes.GetProperty("nextOffset").GetInt32() }))
                    .GetProperty("notes");
                Assert.Equal("较早的随记", Assert.Single(moreNotes.GetProperty("items").EnumerateArray()).GetProperty("content").GetString());

                var progress = Data(await Call("list_record_progress", new { recordId = record.Id, limit = 1 }));
                Assert.Equal("2026-11-17", Assert.Single(progress.GetProperty("items").EnumerateArray()).GetProperty("loggedOn").GetString());
                var moreProgress = Data(await Call("list_record_progress", new { recordId = record.Id, limit = 1, offset = progress.GetProperty("nextOffset").GetInt32() }));
                Assert.Equal("2026-11-19", Assert.Single(moreProgress.GetProperty("items").EnumerateArray()).GetProperty("loggedOn").GetString());
                Assert.True((await Call("search_works", new { limit = 0 })).GetProperty("isError").GetBoolean());
            }

            desktop.Dispose();
            if (allowBackground)
            {
                await Task.Delay(500, timeout.Token);
                var backgroundMatch = Assert.Single(Data(await Call("search_works", new { query = "海边" }))
                    .GetProperty("items").EnumerateArray());
                Assert.Equal(work.Id, backgroundMatch.GetProperty("id").GetString());
                access.SetEnabled(false);
            }
            await process.WaitForExitAsync(timeout.Token);
            Assert.Equal(0, process.ExitCode);
        }
        finally
        {
            if (!process.HasExited)
            {
                process.Kill();
                await process.WaitForExitAsync();
            }
        }

        if (allowBackground) return;

        await using var connection = await new SqliteConnectionFactory(Database.OpenReadOnly(fixture.Database.DatabasePath)).OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = "DELETE FROM works;";
        Assert.Equal(8, (await Assert.ThrowsAsync<SqliteException>(() => command.ExecuteNonQueryAsync())).SqliteErrorCode);
    }
}
