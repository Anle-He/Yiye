using Microsoft.Data.Sqlite;

namespace Yiye.Data;

public abstract class SqliteStore(Database database)
{
    protected Database Database { get; } = database;
    protected Task<SqliteConnection> OpenAsync() => new SqliteConnectionFactory(Database).OpenAsync();

    protected static void BindPage(SqliteCommand command, int? limit, int offset)
    {
        command.Parameters.AddWithValue("$limit", limit ?? -1);
        command.Parameters.AddWithValue("$offset", offset);
    }

    protected string? ReadCoverPath(SqliteDataReader reader, int workIdColumn, int fileNameColumn)
    {
        if (reader.IsDBNull(fileNameColumn)) return null;
        var path = Database.GetCoverFilePath(reader.GetString(workIdColumn), reader.GetString(fileNameColumn));
        return File.Exists(path) ? path : null;
    }
}
