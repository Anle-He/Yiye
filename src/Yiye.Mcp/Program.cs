using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using Yiye.Data;
using Yiye.Mcp;

if (args.Length != 0 && (args.Length != 2 || args[0] != "--database" || !Path.IsPathFullyQualified(args[1])))
{
    Console.Error.WriteLine("Usage: Yiye.Mcp.exe [--database <absolute path to records.db>]");
    return 2;
}

var database = Database.OpenReadOnly(args.Length == 2 ? args[1] : null, pooling: true);
var lifetime = new McpLifetime(new McpAccess(database.DatabasePath));
var tools = new LibraryTools(database, lifetime);

await using var server = McpServer.Create(new StreamServerTransport(Console.OpenStandardInput(), Console.OpenStandardOutput()),
    new McpServerOptions
    {
        ServerInfo = new Implementation { Name = "yiye", Version = typeof(LibraryTools).Assembly.GetName().Version!.ToString() },
        ToolCollection =
        [
            McpServerTool.Create(tools.GetLibraryOverviewAsync, new()
            {
                Name = "get_library_overview", ReadOnly = true, UseStructuredContent = true,
                Description = "Get library-wide statistics (completed books/screens, in-progress works, top rated works, and top rated authors) in one call."
            }),
            McpServerTool.Create(tools.SearchWorksAsync, new()
            {
                Name = "search_works", ReadOnly = true, UseStructuredContent = true,
                Description = "Search or filter works by title/subtitle/author, kind, status, tag, completion date range, minimum rating, and sort order. Omit filters to browse recent works."
            }),
            McpServerTool.Create(tools.ListTagsAsync, new()
            {
                Name = "list_tags", ReadOnly = true, UseStructuredContent = true,
                Description = "List book or screen tags with work counts and average aggregate ranks."
            }),
            McpServerTool.Create(tools.SearchRecordsAsync, new()
            {
                Name = "search_records", ReadOnly = true, UseStructuredContent = true,
                Description = "Search or browse individual reading and viewing records directly with dates, ratings, and notes, without querying work by work."
            }),
            McpServerTool.Create(tools.SearchThoughtsAsync, new()
            {
                Name = "search_thoughts", ReadOnly = true, UseStructuredContent = true,
                Description = "Search origins and dated thought notes by keyword or date range, or omit filters to browse works with recent reflections."
            }),
            McpServerTool.Create(tools.ListWorkRecordsAsync, new()
            {
                Name = "list_work_records", ReadOnly = true, UseStructuredContent = true,
                Description = "Read one work's metadata, reading or viewing dates, notes, scores, and progress counts. Use the work ID from search_works."
            }),
            McpServerTool.Create(tools.ListWorkThoughtsAsync, new()
            {
                Name = "list_work_thoughts", ReadOnly = true, UseStructuredContent = true,
                Description = "Read why the user started a work and its dated reflections. Use the work ID from search_works or search_thoughts."
            }),
            McpServerTool.Create(tools.ListRecordProgressAsync, new()
            {
                Name = "list_record_progress", ReadOnly = true, UseStructuredContent = true,
                Description = "Read dated minutes or episode counts and notes for a reading or viewing record. Use its record ID from list_work_records or search_records."
            })
        ]
    });

using var shutdown = new CancellationTokenSource();
var watch = lifetime.WatchAsync(shutdown);
try
{
    await server.RunAsync(shutdown.Token);
}
catch (OperationCanceledException) when (shutdown.IsCancellationRequested)
{
}
finally
{
    await shutdown.CancelAsync();
    try
    {
        await watch;
    }
    catch (OperationCanceledException) when (shutdown.IsCancellationRequested)
    {
    }
}
return 0;
