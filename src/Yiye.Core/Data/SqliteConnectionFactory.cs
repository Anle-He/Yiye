using Microsoft.Data.Sqlite;
using Yiye.Models;

namespace Yiye.Data;

public sealed class SqliteConnectionFactory(Database database)
{
    public async Task<SqliteConnection> OpenAsync()
    {
        var connection = new SqliteConnection(database.ConnectionString);
        try
        {
            await connection.OpenAsync();
            connection.CreateCollation("yiye_ordinal", string.CompareOrdinal);
            connection.CreateFunction<int?, int?, int?, int?, int?>(
                "rank_tenths", RatingScale.CalculateTenths, isDeterministic: true);
            connection.CreateFunction<string?, string?, bool>("contains_ordinal_ignore_case",
                static (text, term) => text is not null && term is not null && text.Contains(term, StringComparison.OrdinalIgnoreCase),
                isDeterministic: true);
            var pragma = connection.CreateCommand();
            pragma.CommandText = "PRAGMA busy_timeout = 3000; PRAGMA foreign_keys = ON;";
            await pragma.ExecuteNonQueryAsync();
            return connection;
        }
        catch
        {
            await connection.DisposeAsync();
            throw;
        }
    }

}
