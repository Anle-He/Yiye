using System.Globalization;
using System.IO;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Unicode;
using Yiye.Models;

namespace Yiye.Export;

public static class ThoughtsOkfExporter
{
    private static readonly JsonSerializerOptions MetadataOptions = new()
    {
        Encoder = JavaScriptEncoder.Create(UnicodeRanges.All)
    };

    public static string Render(WorkThoughts thoughts)
    {
        ArgumentNullException.ThrowIfNull(thoughts);

        var work = thoughts.Work;
        var document = new StringBuilder("---\n");
        AppendMetadata(document, "type", "Reading");
        AppendMetadata(document, "title", work.Title);
        AppendMetadata(document, work.Kind == "book" ? "书名" : "名称", work.Title);
        if (work.Kind == "book" && !string.IsNullOrWhiteSpace(work.Author))
            AppendMetadata(document, "作者", work.Author);
        AppendMetadata(document, "yiye_work_id", work.Id);
        document.Append("---\n\n# ").Append(InlineText(work.Title)).Append("\n\n");

        if (!string.IsNullOrWhiteSpace(thoughts.Origin))
            document.Append("## 缘起\n\n").Append(thoughts.Origin).Append("\n\n");

        if (thoughts.Notes.Count > 0)
        {
            document.Append("## 随记\n\n");
            var days = thoughts.Notes
                .OrderBy(note => note.LoggedOn)
                .ThenBy(note => note.CreatedAt)
                .ThenBy(note => note.Id, StringComparer.Ordinal)
                .GroupBy(note => note.LoggedOn);
            foreach (var day in days)
            {
                document.Append("### ")
                    .Append(day.Key.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture))
                    .Append("\n\n");
                foreach (var note in day)
                {
                    document.Append("<!-- yiye_thought_id: ")
                        .Append(JsonSerializer.Serialize(note.Id, MetadataOptions))
                        .Append(" -->\n\n");
                    if (!string.IsNullOrWhiteSpace(note.Location))
                        document.Append("**位置：** ").Append(InlineText(note.Location)).Append("\n\n");
                    document.Append(note.Content).Append("\n\n");
                }
            }
        }

        return document.ToString();
    }

    public static async Task ExportAsync(WorkThoughts thoughts, string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        var document = Render(thoughts);
        var destination = Path.GetFullPath(path);
        var temporaryPath = Path.Combine(
            Path.GetDirectoryName(destination)!, $".yiye-thoughts-{Guid.NewGuid():N}.tmp");

        try
        {
            await using (var stream = new FileStream(
                temporaryPath, FileMode.CreateNew, FileAccess.Write, FileShare.None,
                bufferSize: 4096, FileOptions.Asynchronous))
            await using (var writer = new StreamWriter(stream, new UTF8Encoding(false)))
            {
                await writer.WriteAsync(document);
            }

            File.Move(temporaryPath, destination, overwrite: true);
        }
        finally
        {
            if (File.Exists(temporaryPath))
                File.Delete(temporaryPath);
        }
    }

    private static void AppendMetadata(StringBuilder document, string key, string value) =>
        document.Append(key).Append(": ")
            .Append(JsonSerializer.Serialize(value, MetadataOptions)).Append('\n');

    private static string InlineText(string value) =>
        value.Replace("\r\n", " ").Replace('\r', ' ').Replace('\n', ' ');
}
