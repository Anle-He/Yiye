using System.IO;
using Microsoft.Data.Sqlite;
namespace Yiye.Data;

internal static class DatabaseBackup
{
    public static void Create(SqliteConnection source, string backupPath, int sourceVersion)
    {
        if (!HasUserTables(source)) return;

        // A retry may start from an intermediate schema. Keep the first good snapshot intact.
        if (File.Exists(backupPath) && IsUsable(backupPath))
            backupPath = Path.ChangeExtension(backupPath, $"from-v{sourceVersion}.bak");

        var temporaryPath = backupPath + ".new";
        File.Delete(temporaryPath);
        var backupConnectionString = new SqliteConnectionStringBuilder
        {
            DataSource = temporaryPath,
            Mode = SqliteOpenMode.ReadWriteCreate,
            Pooling = false
        }.ToString();
        try
        {
            using (var destination = new SqliteConnection(backupConnectionString))
            {
                destination.Open();
                source.BackupDatabase(destination);

                if (!CheckIntegrity(destination))
                {
                    throw new InvalidOperationException("The migration backup failed its integrity check.");
                }
            }

            if (File.Exists(backupPath))
            {
                File.Replace(temporaryPath, backupPath, null);
            }
            else
            {
                File.Move(temporaryPath, backupPath);
            }
        }
        finally
        {
            if (File.Exists(temporaryPath))
            {
                File.Delete(temporaryPath);
            }
        }
    }

    private static bool IsUsable(string path)
    {
        try
        {
            using var copy = new SqliteConnection(Database.OpenReadOnly(path).ConnectionString);
            copy.Open();
            return HasUserTables(copy) && CheckIntegrity(copy);
        }
        catch (SqliteException error) when (error.SqliteErrorCode is 11 or 26) // corrupt or not a database
        {
            return false;
        }
    }

    private static bool HasUserTables(SqliteConnection connection)
    {
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT 1 FROM sqlite_master WHERE type='table' AND name NOT LIKE 'sqlite_%' LIMIT 1;";
        return command.ExecuteScalar() is not null;
    }

    private static bool CheckIntegrity(SqliteConnection copy)
    {
        using var check = copy.CreateCommand();
        check.CommandText = "PRAGMA integrity_check;";
        return string.Equals(Convert.ToString(check.ExecuteScalar()), "ok", StringComparison.OrdinalIgnoreCase);
    }
}
