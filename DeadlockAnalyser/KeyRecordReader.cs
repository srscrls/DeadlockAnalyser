using System.Data;
using System.Globalization;
using DeadlockAnalyser.Core;
using Microsoft.Data.SqlClient;

namespace DeadlockAnalyser;

public static class KeyRecordReader
{
    // %%lockres%% is undocumented and can require a scan. Restrict it to small,
    // rowstore partitions with either a clustered locator or a heap RID.
    // Read both sets of key columns because sys.index_columns can omit implicit locators.
    private const string Verify = """
        SELECT QUOTENAME(s.name), QUOTENAME(t.name), QUOTENAME(c.name), p.rows,
               QUOTENAME(i.name), ic.index_id, i.index_id, i.has_filter, i.filter_definition,
               p.partition_number, ps.function_id, QUOTENAME(pf.name), QUOTENAME(pc.name), ci.index_id, ci.is_unique,
               CASE WHEN i.type=2 AND ic.index_id=i.index_id AND ic.key_ordinal=1 THEN
                 (SELECT col.name AS [@name],
                         CASE WHEN i.is_unique=0 AND i.has_filter=0 AND ps.function_id IS NULL THEN ix.key_ordinal END AS [@ordinal],
                         ix.is_descending_key AS [@descending],
                         CASE WHEN ix.column_id IS NOT NULL OR ck.key_ordinal>0 THEN 1 ELSE 0 END AS [@covered],
                         CASE WHEN ix.is_included_column=1 THEN 1 ELSE 0 END AS [@included],
                         CASE WHEN col.system_type_id NOT IN (34,35,99,189) AND col.is_computed=0 AND col.is_hidden=0 THEN 1 ELSE 0 END AS [@eligible]
                  FROM sys.columns col
                  LEFT JOIN sys.index_columns ix ON ix.object_id=col.object_id AND ix.column_id=col.column_id AND ix.index_id=i.index_id
                  LEFT JOIN sys.index_columns ck ON ck.object_id=col.object_id AND ck.column_id=col.column_id AND ck.index_id=1
                  WHERE col.object_id=t.object_id ORDER BY col.column_id
                  FOR XML PATH('column'), ROOT('columns')) END
        FROM sys.partitions p
        JOIN sys.tables t ON t.object_id=p.object_id
        JOIN sys.schemas s ON s.schema_id=t.schema_id
        JOIN sys.indexes i ON i.object_id=p.object_id AND i.index_id=p.index_id
        LEFT JOIN sys.partition_schemes ps ON ps.data_space_id=i.data_space_id
        LEFT JOIN sys.partition_functions pf ON pf.function_id=ps.function_id
        LEFT JOIN sys.index_columns pic ON pic.object_id=i.object_id AND pic.index_id=i.index_id AND pic.partition_ordinal=1
        LEFT JOIN sys.columns pc ON pc.object_id=pic.object_id AND pc.column_id=pic.column_id
        JOIN sys.indexes ci ON ci.object_id=t.object_id AND ci.type IN (0,1) AND ci.is_disabled=0
        LEFT JOIN sys.index_columns ic ON ic.object_id=i.object_id AND ic.key_ordinal>0 AND ic.index_id IN (i.index_id, ci.index_id)
        LEFT JOIN sys.columns c ON c.object_id=ic.object_id AND c.column_id=ic.column_id
        WHERE DB_ID()=@db AND p.hobt_id=@hobt AND s.name=@schema AND t.name=@table
          AND ((@index IS NULL AND i.type=0) OR (i.name=@index AND i.type IN (1,2) AND ic.key_ordinal>0))
          AND i.is_disabled=0 AND i.is_hypothetical=0
          AND (@object IS NULL OR p.object_id=@object)
        ORDER BY CASE WHEN ic.index_id=i.index_id THEN 0 ELSE 1 END, ic.key_ordinal
        """;


    internal static async Task<(KeyCandidate? Key, string Report, Dictionary<string, string> Columns)> ReadAsync(string server, string database,
        DeadlockGraph graph, ResourceLocator target, bool fullRow, CancellationToken token, DatabaseMapping? mapping = null)
    {
        var hash = KeyLock.Hash(graph, target);
        var rid = HeapRid.Address(graph, target);
        if ((rid == null && (hash == null || target.Resource.IndexName == null)) ||
            target.Database == null || target.Schema == null || target.Table == null ||
            string.IsNullOrWhiteSpace(server) ||
            !string.Equals(target.Database, database, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Requires the captured database, table, HoBT and a valid RID or index key hash.");
        // Parse the wait against its original DB ID before validating the destination.
        if (mapping != null)
        {
            target = mapping.Resolve(target, server);
            database = mapping.Target;
        }
        await using var connection = ProcedureReader.Connect(server, database);
        await connection.OpenAsync(token).ConfigureAwait(false);
        using var cmd = connection.CreateCommand();
        cmd.CommandTimeout = 10;
        cmd.CommandText = Verify;
        cmd.Parameters.Add("@db", SqlDbType.Int).Value = target.DatabaseId!.Value;
        cmd.Parameters.Add("@hobt", SqlDbType.BigInt).Value = target.HobtId!.Value;
        cmd.Parameters.Add("@object", SqlDbType.Int).Value = (object?)target.ObjectId ?? DBNull.Value;
        cmd.Parameters.Add("@schema", SqlDbType.NVarChar, 4000).Value = target.Schema;
        cmd.Parameters.Add("@table", SqlDbType.NVarChar, 4000).Value = target.Table;
        cmd.Parameters.Add("@index", SqlDbType.NVarChar, 4000).Value = rid == null ? target.Resource.IndexName! : DBNull.Value;
        var keys = new List<string>();
        string? table = null, index = null, indexColumns = null;
        string? filter = null, partition = null;
        int partitionNumber = 0;
        bool nonUniqueClustered = false, clusteredAccess = false;
        bool hasAccessKey = false, hasLocator = false;
        await using (var catalog = await cmd.ExecuteReaderAsync(token).ConfigureAwait(false))
        {
            while (await catalog.ReadAsync(token).ConfigureAwait(false))
            {
                if (catalog.GetInt64(3) > 100_000)
                    return (null, "Lookup skipped. The index partition exceeds the 100,000 estimated row scan limit.", []);
                // Use the partition scheme of the captured index, even for nonaligned indexes.
                if (table == null && !catalog.IsDBNull(10))
                {
                    if (catalog.IsDBNull(11) || catalog.IsDBNull(12))
                        return (null, "Partition metadata is unavailable.", []);
                    partition = $"$PARTITION.{catalog.GetString(11)}({catalog.GetString(12)}) = @partition";
                    partitionNumber = catalog.GetInt32(9);
                }
                if (table == null && catalog.GetBoolean(7))
                {
                    filter = IndexFilter.Predicate(catalog.IsDBNull(8) ? null : catalog.GetString(8));
                    if (filter == null)
                        return (null, "Filtered index lookup skipped. The filter definition is unavailable or unsupported.", []);
                }
                table = $"{catalog.GetString(0)}.{catalog.GetString(1)}";
                if (rid != null)
                {
                    // INDEX(0) forces the heap. Its lock resource is file:page:slot.
                    index = "0";
                    continue;
                }
                if (!catalog.IsDBNull(15)) indexColumns = catalog.GetString(15);
                index = catalog.GetString(4);
                hasLocator |= catalog.GetInt32(13) == 0;
                nonUniqueClustered = catalog.GetInt32(13) == 1 && !catalog.GetBoolean(14);
                clusteredAccess = catalog.GetInt32(6) == 1;
                int columnIndex = catalog.GetInt32(5);
                hasAccessKey |= columnIndex == catalog.GetInt32(6);
                hasLocator |= columnIndex == 1;
                // A clustered key column can already be part of the nonclustered index.
                string column = catalog.GetString(2);
                if (!keys.Contains(column)) keys.Add(column);
            }
        }
        if (table == null || index == null || (rid == null && (!hasAccessKey || !hasLocator)))
            return (null, "No verified match. Check database ID, HoBT, table, index and permissions. Requires a heap or a rowstore table with a clustered index.", []);

        // Use catalog-quoted names and the regenerated predicate, never captured SQL.
        // A literal predicate lets the optimizer prove that the forced index covers the query.
        string restriction = filter == null ? "" : $"({filter}) AND ";
        // The same row has a different lock hash in each index. Force the captured
        // index for both the initial key lookup and the on-demand full record.
        string projection = fullRow || rid != null ? "*" : string.Join(", ", keys);
        cmd.Parameters.Clear();
        if (partition != null)
        {
            restriction += partition + " AND ";
            cmd.Parameters.Add("@partition", SqlDbType.Int).Value = partitionNumber;
        }
        cmd.Parameters.Add("@lockResource", SqlDbType.VarChar, 32).Value = rid ?? $"({hash})";
        cmd.CommandText = $"""
            SET ANSI_NULLS, ANSI_PADDING, ANSI_WARNINGS, ARITHABORT, CONCAT_NULL_YIELDS_NULL, QUOTED_IDENTIFIER ON;
            SET NUMERIC_ROUNDABORT OFF;
            SELECT TOP (2) {projection} FROM {table} WITH (INDEX({index}))
            WHERE {restriction}%%lockres%% = @lockResource
            OPTION (MAXDOP 1{(filter == null && partition == null ? "" : ", RECOMPILE")})
            """;
        await using var rows = await cmd.ExecuteReaderAsync(token).ConfigureAwait(false);
        if (!await rows.ReadAsync(token).ConfigureAwait(false))
            return (null, "No current match. The row may have changed, been deleted or be invisible to this login.", []);
        var fields = new List<string>();
        var columns = new Dictionary<string, string>(StringComparer.Ordinal);
        var keyFields = new Dictionary<string, string>(StringComparer.Ordinal);
        for (int i = 0; i < rows.FieldCount; i++)
        {
            string value = rows[i] switch
            {
                DBNull => "NULL",
                byte[] bytes => $"[{bytes.Length} bytes]",
                var v => Convert.ToString(v, CultureInfo.InvariantCulture) ?? ""
            };
            var name = rows.GetName(i);
            var quoted = "[" + name.Replace("]", "]]") + "]";
            columns[name] = rows[i] is byte[] bytesValue ? "0x" + Convert.ToHexString(bytesValue) : value;
            fields.Add($"{name} = {(value.Length > 500 ? value[..500] + "…" : value)}");
            if (keys.Contains(quoted)) keyFields[quoted] = $"{name} = {columns[name]}";
        }
        if (await rows.ReadAsync(token).ConfigureAwait(false))
            return (null, "Multiple rows match the lock resource. The record cannot be identified uniquely.", []);
        if (rid != null)
            return (new KeyCandidate($"RID {rid}"), $"Current heap row at {rid}. Physical slots can be reused.", columns);
        if (keys.Any(k => !keyFields.ContainsKey(k))) return (null, "The key columns have changed. Resolve keys again.", []);
        // A duplicate clustered value alone cannot identify the row. Both reads use
        // the captured hash and reject multiple matches before exposing a candidate.
        var candidate = new KeyCandidate(string.Join(" · ", keys.Select(k => keyFields[k])),
            nonUniqueClustered ? hash : null, nonUniqueClustered && clusteredAccess, indexColumns);
        return (candidate, $"One current candidate · {table} · {index} · ({hash})\nKey columns: {string.Join(", ", keys)}\n" +
            "A hash match cannot prove historical identity. Data may have changed.\n\n" +
            string.Join("\n", fields), columns);
    }
}
