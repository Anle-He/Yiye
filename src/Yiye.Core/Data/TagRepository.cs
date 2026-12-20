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
        command.CommandText = $$"""
            SELECT t.id, t.name, t.kind, t.seal, t.parent_id, COUNT(wt.work_id)
            FROM tags t LEFT JOIN tags p ON p.id = t.parent_id
            LEFT JOIN ({{WorkSummarySql.TagMemberships}}) wt ON wt.tag_id = t.id
            GROUP BY t.id
            ORDER BY {{WorkSummarySql.TagOrder}};
            """;
        await using var reader = await command.ExecuteReaderAsync();
        var tags = new List<TagSummary>();
        while (await reader.ReadAsync())
            tags.Add(new(new WorkTag(reader.GetString(0), reader.GetString(1), reader.GetString(2),
                (TagSeal)reader.GetInt32(3), reader.IsDBNull(4) ? null : reader.GetString(4)), reader.GetInt32(5)));
        return tags;
    }

    public async Task AttachAsync(string workId, string rawName, TagSeal? seal = null)
    {
        if (seal.HasValue && !Enum.IsDefined(seal.Value)) throw new ArgumentOutOfRangeException(nameof(seal));
        await using var connection = await OpenAsync();
        await using var transaction = connection.BeginTransaction();
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.Parameters.AddWithValue("$work", workId);
        command.CommandText = "SELECT kind FROM works WHERE id = $work;";
        if (await command.ExecuteScalarAsync() is not string kind)
            throw new InvalidOperationException("这部作品已不存在。");

        // Legacy literal names such as "A/B/C" can still be reused, but never created as a third level.
        var name = WorkTag.NormalizeLiteral(rawName);
        command.CommandText = "SELECT id FROM tags WHERE kind = $kind AND normalized_name = $key;";
        command.Parameters.AddWithValue("$kind", kind);
        command.Parameters.AddWithValue("$key", name.ToLowerInvariant());
        if (await command.ExecuteScalarAsync() is string existingId)
            await LinkAsync(connection, transaction, workId, kind, existingId);
        else
        {
            name = ReadName(name);
            await AttachInTransactionAsync(connection, transaction, workId, kind, name, name.ToLowerInvariant(), seal);
        }
        await transaction.CommitAsync();
    }

    internal static async Task AttachInTransactionAsync(SqliteConnection connection, SqliteTransaction transaction,
        string workId, string kind, string name, string key, TagSeal? seal = null)
    {
        var parentId = await EnsureParentAsync(connection, transaction, kind, name);
        var tagId = await EnsureTagAsync(connection, transaction, kind, name, key, parentId, seal);
        await LinkAsync(connection, transaction, workId, kind, tagId);
    }

    private static async Task LinkAsync(SqliteConnection connection, SqliteTransaction transaction,
        string workId, string kind, string tagId)
    {
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.Parameters.AddWithValue("$work", workId);
        command.Parameters.AddWithValue("$tag", tagId);
        command.Parameters.AddWithValue("$kind", kind);
        command.CommandText = """
            INSERT INTO work_tags (work_id, tag_id, kind) VALUES ($work, $tag, $kind)
            ON CONFLICT (work_id, tag_id) DO NOTHING;
            """;
        await command.ExecuteNonQueryAsync();
    }

    private static async Task<string?> EnsureParentAsync(SqliteConnection connection, SqliteTransaction transaction,
        string kind, string name) => WorkTag.ParentName(name) is { } parent
            ? await EnsureTagAsync(connection, transaction, kind, parent, parent.ToLowerInvariant(), null, null)
            : null;

    private static async Task<string> EnsureTagAsync(SqliteConnection connection, SqliteTransaction transaction,
        string kind, string name, string key, string? parentId, TagSeal? seal)
    {
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.Parameters.AddWithValue("$kind", kind);
        command.Parameters.AddWithValue("$parent", (object?)parentId ?? DBNull.Value);
        command.Parameters.AddWithValue("$id", Guid.NewGuid().ToString("N"));
        command.Parameters.AddWithValue("$name", name);
        command.Parameters.AddWithValue("$key", key);
        command.Parameters.AddWithValue("$seal", (int)(seal ?? WorkTag.InitialSeal(name, kind)));
        command.CommandText = """
            INSERT INTO tags (id, kind, name, normalized_name, seal, parent_id, sort_order)
            VALUES ($id, $kind, $name, $key, $seal, $parent,
                (SELECT COALESCE(MAX(sort_order), 0) + 1 FROM tags WHERE kind = $kind AND parent_id IS $parent))
            ON CONFLICT (kind, normalized_name) DO NOTHING;
            SELECT id FROM tags WHERE kind = $kind AND normalized_name = $key;
            """;
        return (string)(await command.ExecuteScalarAsync())!;
    }

    public async Task MoveAsync(string tagId, int offset)
    {
        if (offset is not (-1 or 1)) throw new ArgumentOutOfRangeException(nameof(offset));
        await using var connection = await OpenAsync();
        await using var transaction = connection.BeginTransaction();
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.Parameters.AddWithValue("$tag", tagId);
        command.CommandText = """
            SELECT t.id, t.sort_order FROM tags t JOIN tags current
              ON current.kind = t.kind AND current.parent_id IS t.parent_id
            WHERE current.id = $tag ORDER BY t.sort_order, t.id;
            """;
        var siblings = new List<(string Id, long Position)>();
        await using (var reader = await command.ExecuteReaderAsync())
            while (await reader.ReadAsync()) siblings.Add((reader.GetString(0), reader.GetInt64(1)));
        var index = siblings.FindIndex(item => item.Id == tagId);
        if (index < 0) throw new InvalidOperationException("这个标签已不存在。");
        var next = index + offset;
        if (next < 0 || next >= siblings.Count) return;
        command.CommandText = """
            UPDATE tags SET sort_order = CASE WHEN id = $tag THEN $to ELSE $from END
            WHERE id IN ($tag, $other);
            """;
        command.Parameters.AddWithValue("$other", siblings[next].Id);
        command.Parameters.AddWithValue("$to", siblings[next].Position);
        command.Parameters.AddWithValue("$from", siblings[index].Position);
        await command.ExecuteNonQueryAsync();
        await transaction.CommitAsync();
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

    public async Task RenameAsync(string tagId, string rawName, TagSeal? seal = null)
    {
        var name = ReadName(rawName);
        if (seal.HasValue && !Enum.IsDefined(seal.Value)) throw new ArgumentOutOfRangeException(nameof(seal));
        await using var connection = await OpenAsync();
        await using var transaction = connection.BeginTransaction();
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.Parameters.AddWithValue("$tag", tagId);
        command.CommandText = "SELECT kind FROM tags WHERE id = $tag;";
        if (await command.ExecuteScalarAsync() is not string kind)
            throw new InvalidOperationException("这个标签已不存在。");

        command.CommandText = "SELECT id, name FROM tags WHERE parent_id = $tag;";
        var children = new List<(string Id, string Name)>();
        await using (var reader = await command.ExecuteReaderAsync())
            while (await reader.ReadAsync())
            {
                var child = reader.GetString(1);
                children.Add((reader.GetString(0), ReadName(name + child[child.IndexOf('/')..])));
            }
        var parentId = await EnsureParentAsync(connection, transaction, kind, name);
        if (parentId == tagId) throw new InvalidOperationException("标签不能成为自己的上级。");
        command.CommandText = """
            UPDATE tags SET name = $name, normalized_name = $key, seal = COALESCE($seal, seal), parent_id = $parent,
                sort_order = CASE WHEN parent_id IS $parent THEN sort_order ELSE
                    (SELECT COALESCE(MAX(sort_order), 0) + 1 FROM tags WHERE kind = $kind AND parent_id IS $parent) END
            WHERE id = $tag;
            """;
        command.Parameters.AddWithValue("$kind", kind);
        var parent = command.Parameters.AddWithValue("$parent", (object?)parentId ?? DBNull.Value);
        var label = command.Parameters.AddWithValue("$name", name);
        var key = command.Parameters.AddWithValue("$key", name.ToLowerInvariant());
        var stamp = command.Parameters.AddWithValue("$seal", seal.HasValue ? (int)seal.Value : DBNull.Value);
        try
        {
            await command.ExecuteNonQueryAsync();
            parent.Value = tagId;
            stamp.Value = DBNull.Value;
            foreach (var child in children)
            {
                command.Parameters["$tag"].Value = child.Id;
                label.Value = child.Name;
                key.Value = child.Name.ToLowerInvariant();
                await command.ExecuteNonQueryAsync();
            }
            await transaction.CommitAsync();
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
            check.CommandText = "SELECT 1 FROM tags WHERE parent_id = $id LIMIT 1;";
            idParam.Value = sourceTagId;
            if (await check.ExecuteScalarAsync() is not null)
                throw new InvalidOperationException("请先移出下属标签，再合并这个一级标签。");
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
        command.CommandText = "DELETE FROM tags WHERE id = $tag AND NOT EXISTS (SELECT 1 FROM tags WHERE parent_id = $tag);";
        command.Parameters.AddWithValue("$tag", tagId);
        if (await command.ExecuteNonQueryAsync() == 0)
            throw new InvalidOperationException("标签已不存在，或仍有下属标签。请先移出下属标签。");
    }

    public async Task<int> DeleteUnusedAsync()
    {
        await using var connection = await OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = $"DELETE FROM tags WHERE id NOT IN (SELECT tag_id FROM ({WorkSummarySql.TagMemberships}));";
        return await command.ExecuteNonQueryAsync();
    }

    private static string ReadName(string rawName)
    {
        var name = WorkTag.NormalizeName(rawName);
        if (name.Contains('/') && WorkTag.ParentName(name) is null)
            throw new ArgumentException("标签只支持两级，请使用「一级标签/二级标签」格式。");
        if (name.Length == 0 || new StringInfo(name).LengthInTextElements > 24 || name.Any(char.IsControl))
            throw new ArgumentException("请输入 1 到 24 个字符的标签名称。");
        return name;
    }
}
