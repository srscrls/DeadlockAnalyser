using DeadlockAnalyser.Core;
using System.Data;

namespace DeadlockAnalyser;

internal static class PageReader
{
    public static async Task<(string Info, List<PageField> Fields)> ReadAsync(
        string server, ResourceLocator target, CancellationToken token)
    {
        if (string.IsNullOrWhiteSpace(server) || string.IsNullOrWhiteSpace(target.Database) ||
            target.DatabaseId is not > 0 || target.FileId is not > 0 || target.PageId is not > 0 ||
            target.HobtId == null && target.ObjectId == null)
            throw new InvalidOperationException("The original server, database, page and owner identifiers are required.");

        await using var connection = MetadataReader.CreateConnection(server, target.Database);
        await connection.OpenAsync(token).ConfigureAwait(false);
        using var cmd = connection.CreateCommand();
        cmd.CommandTimeout = 15;
        cmd.CommandText = "SELECT DB_ID()";
        int db = Convert.ToInt32(await cmd.ExecuteScalarAsync(token).ConfigureAwait(false));
        if (target.CheckTarget(connection.Database, db, false) is string error)
            throw new InvalidOperationException(error);

        cmd.CommandText = """
            SELECT p.object_id, p.index_id, p.partition_id, p.hobt_id, s.name, o.name,
                   i.name, pi.page_type_desc, pi.slot_count
            FROM sys.dm_db_page_info(DB_ID(), @file, @page, 'DETAILED') pi
            JOIN sys.partitions p ON p.partition_id = pi.partition_id
                AND p.object_id = pi.object_id AND p.index_id = pi.index_id
            JOIN sys.tables o ON o.object_id = p.object_id
            JOIN sys.schemas s ON s.schema_id = o.schema_id
            JOIN sys.indexes i ON i.object_id = p.object_id AND i.index_id = p.index_id
            WHERE pi.page_type_desc IN ('DATA_PAGE', 'INDEX_PAGE')
                AND (@hobt IS NULL OR p.hobt_id = @hobt)
                AND (@obj IS NULL OR p.object_id = @obj)
                AND (@schema IS NULL OR s.name = @schema)
                AND (@name IS NULL OR o.name = @name)
                AND (@index IS NULL OR i.name = @index)
            """;
        void Param(string key, SqlDbType type, object? value) =>
            cmd.Parameters.Add(key, type, type == SqlDbType.NVarChar ? 4000 : 0).Value = value ?? DBNull.Value;
        Param("@file", SqlDbType.Int, target.FileId);
        Param("@page", SqlDbType.Int, target.PageId);
        Param("@hobt", SqlDbType.BigInt, target.HobtId);
        Param("@obj", SqlDbType.Int, target.ObjectId);
        Param("@schema", SqlDbType.NVarChar, target.Schema);
        Param("@name", SqlDbType.NVarChar, target.Table);
        Param("@index", SqlDbType.NVarChar, target.Resource.IndexName);
        string info, obj, index, partition;
        await using (var r = await cmd.ExecuteReaderAsync(token).ConfigureAwait(false))
        {
            if (!await r.ReadAsync(token).ConfigureAwait(false))
                throw new InvalidOperationException("No matching data or index page. The page may have moved, been reused or be inaccessible.");
            obj = $"{r[0]}";
            index = $"{r[1]}";
            partition = $"{r[2]}";
            info = $"{r[4]}.{r[5]} · {r[7]} · {r[8]} slots\nObject {obj} · Index {index} {r[6]} · Partition {partition} · HoBT {r[3]}";
        }

        // DBCC accepts literal identifiers. Only validated integer IDs enter the command.
        cmd.Parameters.Clear();
        cmd.CommandText = FormattableString.Invariant(
            $"DBCC PAGE ({db}, {target.FileId.Value}, {target.PageId.Value}, 3) WITH TABLERESULTS, NO_INFOMSGS");
        var fields = new List<PageField>();
        await using var page = await cmd.ExecuteReaderAsync(token).ConfigureAwait(false);
        do
        {
            if (page.FieldCount != 4) continue;
            while (await page.ReadAsync(token).ConfigureAwait(false))
                fields.Add(new($"{page[0]}", $"{page[1]}", $"{page[2]}", page.IsDBNull(3) ? "NULL" : $"{page[3]}"));
        } while (await page.NextResultAsync(token).ConfigureAwait(false));

        string? Header(string name) => fields.FirstOrDefault(f => f.Header && f.Field == name)?.Value.Trim();
        if (Header("m_pageId") != $"({target.FileId}:{target.PageId})" ||
            Header("Metadata: ObjectId") != obj || Header("Metadata: IndexId") != index ||
            Header("Metadata: PartitionId") != partition)
            throw new InvalidOperationException("DBCC returned a different or unrecognised page header. Records were withheld.");
        return (info, fields);
    }
}
