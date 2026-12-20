using System.Globalization;
using Microsoft.Data.Sqlite;
using Yiye.Models;

namespace Yiye.Data;

public sealed class TagRepository(Database database) : SqliteStore(database)
{
    public async Task<IReadOnlyList<TagSummary>> GetSummariesAsync()
    {
        await using var connection = await OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT t.id, t.name, t.kind, t.seal, COUNT(wt.work_id)
            FROM tags t LEFT JOIN work_tags wt ON wt.tag_id = t.id
            GROUP BY t.id
            ORDER BY COUNT(wt.work_id) DESC, t.normalized_name, t.id;
            """;
        await using var reader = await command.ExecuteReaderAsync();
        var tags = new List<TagSummary>();
        while (await reader.ReadAsync())
            tags.Add(new(new WorkTag(reader.GetString(0), reader.GetString(1), reader.GetString(2),
                (TagSeal)reader.GetInt32(3)), reader.GetInt32(4)));
        return tags;
    }

    public async Task AttachAsync(string workId, string rawName, TagSeal? seal = null)
    {
        var name = ReadName(rawName);
        if (seal.HasValue && !Enum.IsDefined(seal.Value)) throw new ArgumentOutOfRangeException(nameof(seal));
        await using var connection = await OpenAsync();
        await using var transaction = connection.BeginTransaction();
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.Parameters.AddWithValue("$work", workId);
        command.CommandText = "SELECT kind FROM works WHERE id = $work;";
        if (await command.ExecuteScalarAsync() is not string kind)
            throw new InvalidOperationException("这部作品已不存在。");

        await AttachInTransactionAsync(connection, transaction, workId, kind, name, name.ToLowerInvariant(), seal);
        await transaction.CommitAsync();
    }

    internal static async Task AttachInTransactionAsync(SqliteConnection connection, SqliteTransaction transaction,
        string workId, string kind, string name, string key, TagSeal? seal = null)
    {
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.Parameters.AddWithValue("$work", workId);
        command.Parameters.AddWithValue("$kind", kind);
        command.Parameters.AddWithValue("$id", Guid.NewGuid().ToString("N"));
        command.Parameters.AddWithValue("$name", name);
        command.Parameters.AddWithValue("$key", key);
        command.Parameters.AddWithValue("$seal", (int)(seal ?? WorkTag.InitialSeal(name, kind)));
        command.CommandText = """
            INSERT INTO tags (id, kind, name, normalized_name, seal)
            VALUES ($id, $kind, $name, $key, $seal)
            ON CONFLICT (kind, normalized_name) DO NOTHING;
            INSERT INTO work_tags (work_id, tag_id, kind)
            SELECT $work, id, kind FROM tags WHERE kind = $kind AND normalized_name = $key
            ON CONFLICT (work_id, tag_id) DO NOTHING;
            """;
        await command.ExecuteNonQueryAsync();
    }

    public async Task SetSealAsync(string tagId, TagSeal seal)
    {
        if (!Enum.IsDefined(seal)) throw new ArgumentOutOfRangeException(nameof(seal));
        await using var connection = await OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = "UPDATE tags SET seal = $seal WHERE id = $tag;";
        command.Parameters.AddWithValue("$seal", (int)seal);
        command.Parameters.AddWithValue("$tag", tagId);
        if (await command.ExecuteNonQueryAsync() == 0)
            throw new InvalidOperationException("这个标签已不存在。");
    }

    public async Task DetachAsync(string workId, string tagId)
    {
        await using var connection = await OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = "DELETE FROM work_tags WHERE work_id = $work AND tag_id = $tag;";
        command.Parameters.AddWithValue("$work", workId);
        command.Parameters.AddWithValue("$tag", tagId);
        await command.ExecuteNonQueryAsync();
    }

    public async Task RenameAsync(string tagId, string rawName)
    {
        var name = ReadName(rawName);
        await using var connection = await OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = "UPDATE tags SET name = $name, normalized_name = $key WHERE id = $tag;";
        command.Parameters.AddWithValue("$tag", tagId);
        command.Parameters.AddWithValue("$name", name);
        command.Parameters.AddWithValue("$key", name.ToLowerInvariant());
        try
        {
            if (await command.ExecuteNonQueryAsync() == 0)
                throw new InvalidOperationException("这个标签已不存在。");
        }
        catch (SqliteException exception) when (exception.SqliteExtendedErrorCode == 2067)
        {
            throw new InvalidOperationException("同类作品已有这个标签，请换一个名称或使用合并功能。", exception);
        }
    }

    public async Task MergeAsync(string sourceTagId, string targetTagId)
    {
        if (string.Equals(sourceTagId, targetTagId, StringComparison.Ordinal))
            throw new InvalidOperationException("不能将标签合并到自身。");

        await using var connection = await OpenAsync();
        await using var transaction = connection.BeginTransaction();

        string? sourceKind;
        string? targetKind;
        await using (var check = connection.CreateCommand())
        {
            check.Transaction = transaction;
            check.CommandText = "SELECT kind FROM tags WHERE id = $id;";
            var idParam = check.Parameters.Add("$id", SqliteType.Text);
            idParam.Value = sourceTagId;
            sourceKind = await check.ExecuteScalarAsync() as string;
            idParam.Value = targetTagId;
            targetKind = await check.ExecuteScalarAsync() as string;
        }

        if (sourceKind is null || targetKind is null)
            throw new InvalidOperationException("所选标签已不存在。");
        if (!string.Equals(sourceKind, targetKind, StringComparison.Ordinal))
            throw new InvalidOperationException("只能合并同类作品下的标签。");

        await using (var merge = connection.CreateCommand())
        {
            merge.Transaction = transaction;
            merge.CommandText = """
                INSERT INTO work_tags (work_id, tag_id, kind)
                SELECT work_id, $target, kind FROM work_tags WHERE tag_id = $source
                ON CONFLICT (work_id, tag_id) DO NOTHING;
                DELETE FROM tags WHERE id = $source;
                """;
            merge.Parameters.AddWithValue("$source", sourceTagId);
            merge.Parameters.AddWithValue("$target", targetTagId);
            await merge.ExecuteNonQueryAsync();
        }

        await transaction.CommitAsync();
    }

    public async Task DeleteAsync(string tagId)
    {
        await using var connection = await OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = "DELETE FROM tags WHERE id = $tag;";
        command.Parameters.AddWithValue("$tag", tagId);
        if (await command.ExecuteNonQueryAsync() == 0)
            throw new InvalidOperationException("这个标签已不存在。");
    }

    public async Task<int> DeleteUnusedAsync()
    {
        await using var connection = await OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = "DELETE FROM tags WHERE NOT EXISTS (SELECT 1 FROM work_tags wt WHERE wt.tag_id = tags.id);";
        return await command.ExecuteNonQueryAsync();
    }

    private static string ReadName(string rawName)
    {
        var name = WorkTag.NormalizeName(rawName);
        if (name.Length == 0 || new StringInfo(name).LengthInTextElements > 24 || name.Any(char.IsControl))
            throw new ArgumentException("请输入 1 到 24 个字符的标签名称。");
        return name;
    }
}
