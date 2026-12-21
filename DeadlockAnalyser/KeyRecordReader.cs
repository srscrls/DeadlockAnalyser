using System.Data;
using System.Globalization;
using DeadlockAnalyser.Core;
using Microsoft.Data.SqlClient;

namespace DeadlockAnalyser;

public static class KeyRecordReader
{
    // %%lockres%% is undocumented and can require a scan. Restrict it to small,
    // non-partitioned unique clustered rowstore indexes on the original database.
    private const string Verify = """
        SELECT QUOTENAME(s.name), QUOTENAME(t.name), QUOTENAME(c.name), p.rows
        FROM sys.partitions p
        JOIN sys.tables t ON t.object_id=p.object_id
        JOIN sys.schemas s ON s.schema_id=t.schema_id
        JOIN sys.indexes i ON i.object_id=p.object_id AND i.index_id=p.index_id
        JOIN sys.index_columns ic ON ic.object_id=i.object_id AND ic.index_id=i.index_id
        JOIN sys.columns c ON c.object_id=ic.object_id AND c.column_id=ic.column_id
        WHERE DB_ID()=@db AND p.hobt_id=@hobt AND s.name=@schema AND t.name=@table
          AND i.name=@index AND i.type=1 AND i.is_unique=1 AND i.is_disabled=0
          AND ic.key_ordinal>0 AND (@object IS NULL OR p.object_id=@object)
          AND NOT EXISTS (SELECT 1 FROM sys.partitions p2 WHERE p2.object_id=p.object_id
                          AND p2.index_id=p.index_id AND p2.partition_number<>p.partition_number)
        ORDER BY ic.key_ordinal
        """;

    public static async Task<string> FindAsync(string server, string database, DeadlockGraph graph,
        ResourceLocator target, bool fullRow, CancellationToken token) =>
        (await ReadAsync(server, database, graph, target, fullRow, token).ConfigureAwait(false)).Report;

    internal static async Task<(string? Key, string Report, Dictionary<string, string> Columns)> ReadAsync(string server, string database,
        DeadlockGraph graph, ResourceLocator target, bool fullRow, CancellationToken token)
    {
        var hash = KeyLock.Hash(graph, target);
        if (hash == null || target.Database == null || target.Schema == null || target.Table == null ||
            target.Resource.IndexName == null || string.IsNullOrWhiteSpace(server) ||
            !string.Equals(target.Database, database, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Requires the captured database, key hash, table, index and HoBT.");
        await using var connection = MetadataReader.CreateConnection(server, database);
        await connection.OpenAsync(token).ConfigureAwait(false);
        using var cmd = connection.CreateCommand();
        cmd.CommandTimeout = 10;
        cmd.CommandText = Verify;
        cmd.Parameters.Add("@db", SqlDbType.Int).Value = target.DatabaseId!.Value;
        cmd.Parameters.Add("@hobt", SqlDbType.BigInt).Value = target.HobtId!.Value;
        cmd.Parameters.Add("@object", SqlDbType.Int).Value = (object?)target.ObjectId ?? DBNull.Value;
        cmd.Parameters.Add("@schema", SqlDbType.NVarChar, 4000).Value = target.Schema;
        cmd.Parameters.Add("@table", SqlDbType.NVarChar, 4000).Value = target.Table;
        cmd.Parameters.Add("@index", SqlDbType.NVarChar, 4000).Value = target.Resource.IndexName;
        var keys = new List<string>();
        string? table = null;
        await using (var catalog = await cmd.ExecuteReaderAsync(token).ConfigureAwait(false))
        {
            while (await catalog.ReadAsync(token).ConfigureAwait(false))
            {
                if (catalog.GetInt64(3) > 100_000)
                    return (null, "Lookup skipped. The index exceeds the 100,000 estimated row scan limit.", []);
                table = $"{catalog.GetString(0)}.{catalog.GetString(1)}";
                keys.Add(catalog.GetString(2));
            }
        }
        if (table == null) return (null, "No verified match. Check database ID, HoBT, table, index and permissions. Only single-partition unique clustered indexes are supported.", []);

        // Only server-quoted catalog names enter the SQL. No XML or captured SQL is interpolated.
        string projection = fullRow ? "*" : string.Join(", ", keys);
        cmd.Parameters.Clear();
        cmd.Parameters.Add("@hash", SqlDbType.VarChar, 14).Value = $"({hash})";
        cmd.CommandText = $"""
            SELECT TOP (2) {projection} FROM {table} WITH (INDEX(1))
            WHERE %%lockres%% = @hash
            OPTION (MAXDOP 1)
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
            return (null, "Multiple rows match the key hash. The record cannot be identified uniquely.", []);
        if (keys.Any(k => !keyFields.ContainsKey(k))) return (null, "The key columns have changed. Resolve keys again.", []);
        return (string.Join(" · ", keys.Select(k => keyFields[k])), $"One current candidate · {table} · ({hash})\nIndex key: {string.Join(", ", keys)}\n" +
            "A hash match cannot prove historical identity. Data may have changed.\n\n" +
            string.Join("\n", fields), columns);
    }
}
