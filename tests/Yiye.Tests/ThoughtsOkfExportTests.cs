using System.Text;
using System.Text.Json;
using Yiye.Export;
using Yiye.Models;

namespace Yiye.Tests;

public sealed class ThoughtsOkfExportTests
{
    [Fact]
    public void Render_QuotesMetadataAndPreservesChineseMarkdownContent()
    {
        var work = new MediaWork
        {
            Id = "stable-work-id",
            Title = "书名：\"思绪\"\n---\ntype: Other",
            Author = "作者：\"甲\"\r\n另一行",
            Kind = "book",
            PrimaryCoverPath = @"C:\private-machine\covers\cover.png"
        };
        const string origin = "缘起的第一行。\r\n\r\n> 原有引用\n";
        const string content = "中文正文：\"引号\"\r\n\r\n- 保留列表\n  第二行\n\n```text\n---\n```";
        var note = Note(work.Id, "stable-note-id", new DateOnly(2026, 11, 8), content, "第三章：练习");

        var rendered = ThoughtsOkfExporter.Render(new WorkThoughts(work, origin, [note]));
        var metadata = ReadMetadata(rendered);

        Assert.Equal("Reading", metadata["type"]);
        Assert.Equal(work.Title, metadata["title"]);
        Assert.Equal(work.Title, metadata["书名"]);
        Assert.Equal(work.Author, metadata["作者"]);
        Assert.Equal(work.Id, metadata["yiye_work_id"]);
        Assert.Equal(5, metadata.Count);
        Assert.Contains(origin, rendered);
        Assert.Contains(content, rendered);
        Assert.Contains("**位置：** 第三章：练习", rendered);
        Assert.Contains("### 2026-11-08", rendered);
        Assert.DoesNotContain(work.PrimaryCoverPath, rendered);
    }

    [Fact]
    public void Render_GroupsSameDayNotesAndUsesStableChronologicalOrder()
    {
        var work = Book();
        var firstDate = new DateOnly(2026, 11, 7);
        var lastDate = new DateOnly(2026, 11, 8);
        var first = Note(work.Id, "note-a", firstDate, "同日第一条");
        var second = Note(work.Id, "note-b", firstDate, "同日第二条");
        var later = Note(work.Id, "note-c", lastDate, "次日随记");

        var rendered = ThoughtsOkfExporter.Render(new WorkThoughts(work, null, [later, second, first]));
        var reordered = ThoughtsOkfExporter.Render(new WorkThoughts(work, null, [first, later, second]));

        Assert.Equal(rendered, reordered);
        Assert.Equal(1, rendered.Split("### 2026-11-07").Length - 1);
        Assert.True(rendered.IndexOf("同日第一条", StringComparison.Ordinal) < rendered.IndexOf("同日第二条", StringComparison.Ordinal));
        Assert.True(rendered.IndexOf("同日第二条", StringComparison.Ordinal) < rendered.IndexOf("次日随记", StringComparison.Ordinal));
        Assert.Contains("<!-- yiye_thought_id: \"note-a\" -->", rendered);
        Assert.Contains("<!-- yiye_thought_id: \"note-b\" -->", rendered);
        Assert.Equal(work.Id, ReadMetadata(rendered)["yiye_work_id"]);
        Assert.DoesNotContain("**位置：**", rendered);
    }

    [Fact]
    public void Render_ScreenWorkUsesNameAndOmitsBookAuthor()
    {
        var work = new MediaWork
        {
            Title = "一部电影",
            Author = "不适用的书籍作者",
            Kind = "screen"
        };

        var rendered = ThoughtsOkfExporter.Render(new WorkThoughts(work, "想记录观影时的感受。", []));
        var metadata = ReadMetadata(rendered);

        Assert.Equal("Reading", metadata["type"]);
        Assert.Equal(work.Title, metadata["名称"]);
        Assert.False(metadata.ContainsKey("书名"));
        Assert.False(metadata.ContainsKey("作者"));
        Assert.DoesNotContain(work.Author, rendered);
    }

    [Fact]
    public async Task ExportAsync_WritesUtf8AndReplacesAnExistingFileWithoutExtraArtifacts()
    {
        var directory = NewTemporaryDirectory();
        try
        {
            var path = Path.Combine(directory, "思绪.md");
            await File.WriteAllTextAsync(path, "旧的导出");
            var work = Book();
            var thoughts = new WorkThoughts(work, "这次阅读的缘起。",
                [Note(work.Id, "note-id", new DateOnly(2026, 11, 8), "保留中文随记。")]);

            await ThoughtsOkfExporter.ExportAsync(thoughts, path);

            var bytes = await File.ReadAllBytesAsync(path);
            Assert.Equal(ThoughtsOkfExporter.Render(thoughts), Encoding.UTF8.GetString(bytes));
            Assert.False(bytes.AsSpan().StartsWith(Encoding.UTF8.GetPreamble()));
            Assert.Equal(path, Assert.Single(Directory.GetFiles(directory)));
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public async Task ExportAsync_FailedReplacementPreservesExistingFileAndCleansTemporaryFile()
    {
        var directory = NewTemporaryDirectory();
        try
        {
            var path = Path.Combine(directory, "locked.md");
            const string original = "已有内容应保持完整。";
            await File.WriteAllTextAsync(path, original);
            var work = Book();

            using (var locked = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                var exception = await Record.ExceptionAsync(() =>
                    ThoughtsOkfExporter.ExportAsync(new WorkThoughts(work, "新的缘起", []), path));
                Assert.True(exception is IOException or UnauthorizedAccessException,
                    $"Expected an I/O or access failure, but got {exception?.GetType().Name ?? "no exception"}.");
            }

            Assert.Equal(original, await File.ReadAllTextAsync(path));
            Assert.Equal(path, Assert.Single(Directory.GetFiles(directory)));
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    private static Dictionary<string, string> ReadMetadata(string document)
    {
        Assert.StartsWith("---\n", document);
        var end = document.IndexOf("\n---\n", 4, StringComparison.Ordinal);
        Assert.True(end > 4);
        return document[4..end].Split('\n').ToDictionary(
            line => line[..line.IndexOf(": ", StringComparison.Ordinal)],
            line => JsonSerializer.Deserialize<string>(line[(line.IndexOf(": ", StringComparison.Ordinal) + 2)..])!);
    }

    private static MediaWork Book() => new()
    {
        Id = "known-work-id",
        Title = "阅读中的思绪",
        Kind = "book"
    };

    private static ThoughtNote Note(string workId, string id, DateOnly date, string content, string? location = null) => new()
    {
        Id = id,
        WorkId = workId,
        LoggedOn = date,
        Content = content,
        Location = location,
        CreatedAt = new DateTimeOffset(2026, 11, 8, 10, 0, 0, TimeSpan.FromHours(8)),
        UpdatedAt = new DateTimeOffset(2026, 11, 8, 10, 0, 0, TimeSpan.FromHours(8))
    };

    private static string NewTemporaryDirectory()
    {
        var path = Path.Combine(Path.GetTempPath(), "Yiye.ThoughtsExport.Tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(path);
        return path;
    }
}
