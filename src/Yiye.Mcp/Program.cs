using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using Yiye.Data;
using Yiye.Mcp;

if (args.Length != 0 && (args.Length != 2 || args[0] != "--database" || !Path.IsPathFullyQualified(args[1])))
{
    Console.Error.WriteLine("Usage: Yiye.Mcp.exe [--database <absolute path to records.db>]");
    return 2;
}

var database = Database.OpenReadOnly(args.Length == 2 ? args[1] : null);
var lifetime = new McpLifetime(new McpAccess(database.DatabasePath));
if (!lifetime.CanRun())
{
    Console.Error.WriteLine("Open Yiye and confirm MCP read access is enabled in Settings.");
    return 0;
}

var tools = new LibraryTools(database, lifetime);
await using var server = McpServer.Create(new StreamServerTransport(Console.OpenStandardInput(), Console.OpenStandardOutput()),
    new McpServerOptions
    {
        ServerInfo = new Implementation { Name = "yiye", Version = typeof(LibraryTools).Assembly.GetName().Version!.ToString() },
        ToolCollection =
        [
            McpServerTool.Create(tools.SearchWorksAsync, new()
            {
                Name = "search_works", ReadOnly = true, UseStructuredContent = true,
                Description = "Search the local Yiye library by title, subtitle, or author. Omit query to browse recent works."
            }),
            McpServerTool.Create(tools.ListWorkRecordsAsync, new()
            {
                Name = "list_work_records", ReadOnly = true, UseStructuredContent = true,
                Description = "Read one work's metadata, reading or viewing dates, notes, scores, and progress counts. Use the work ID from search_works."
            }),
            McpServerTool.Create(tools.ListWorkThoughtsAsync, new()
            {
                Name = "list_work_thoughts", ReadOnly = true, UseStructuredContent = true,
                Description = "Read why the user started a work and its dated reflections. Use the work ID from search_works."
            }),
            McpServerTool.Create(tools.ListRecordProgressAsync, new()
            {
                Name = "list_record_progress", ReadOnly = true, UseStructuredContent = true,
                Description = "Read dated minutes or episode counts and notes for a reading or viewing record. Use its record ID from list_work_records."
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
