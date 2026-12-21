using System.Data;
using DeadlockAnalyser.Core;
using Microsoft.Data.SqlClient;

namespace DeadlockAnalyser;

public static class MetadataReader
{
    private const string Catalog = """
        SELECT s.name, o.name, o.object_id, i.index_id, i.name, i.type_desc,
               i.is_unique, i.is_primary_key, i.is_disabled, i.filter_definition,
               p.partition_number, p.partition_id, p.hobt_id,
               ic.key_ordinal, ic.is_descending_key, ic.is_included_column, c.name
        FROM sys.objects o
        JOIN sys.schemas s ON s.schema_id = o.schema_id
        LEFT JOIN sys.indexes i ON i.object_id = o.object_id
        LEFT JOIN sys.partitions p ON p.object_id = i.object_id AND p.index_id = i.index_id
        LEFT JOIN sys.index_columns ic ON ic.object_id = i.object_id AND ic.index_id = i.index_id
        LEFT JOIN sys.columns c ON c.object_id = ic.object_id AND c.column_id = ic.column_id
        WHERE (@obj IS NULL OR o.object_id = @obj)
          AND (@hobt IS NULL OR p.hobt_id = @hobt)
          AND (@partition IS NULL OR p.partition_id = @partition)
          AND (@idx IS NULL OR i.index_id = @idx)
          AND (@table IS NULL OR o.name = @table)
          AND (@schema IS NULL OR s.name = @schema)
          AND (@indexName IS NULL OR i.name = @indexName)
        ORDER BY i.index_id, p.partition_number, ic.is_included_column, ic.key_ordinal, ic.index_column_id
        """;

    internal static SqlConnection CreateConnection(string server, string database)
    {
        var settings = new SqlConnectionStringBuilder
        {
            DataSource = server, InitialCatalog = database, IntegratedSecurity = true,
            Encrypt = SqlConnectionEncryptOption.Mandatory, TrustServerCertificate = server == "lpc:localhost",
            ApplicationName = "DeadlockAnalyser", ConnectTimeout = 8
        };
        return new SqlConnection(settings.ConnectionString);
    }

    public static async Task<string> ResolveAsync(string server, string database, ResourceLocator target,
        bool namesOnly, CancellationToken token)
    {
        if (string.IsNullOrWhiteSpace(server) || string.IsNullOrWhiteSpace(database) || database.Length > 128)
            throw new ArgumentException("Enter a server and database.");
        if (target.Resource.IsExchange) throw new ArgumentException("Exchange resources have no physical lock metadata.");
        await using var connection = CreateConnection(server, database);
        await connection.OpenAsync(token).ConfigureAwait(false);
        using var cmd = connection.CreateCommand();
        cmd.CommandTimeout = 15;
        cmd.CommandText = "SELECT DB_ID()";
        int dbid = Convert.ToInt32(await cmd.ExecuteScalarAsync(token).ConfigureAwait(false));
        if (target.CheckTarget(connection.Database, dbid, namesOnly) is string problem)
            throw new InvalidOperationException(problem);

        int? obj = namesOnly ? null : target.ObjectId;
        int? index = null;
        long? partition = null;
        var report = new System.Text.StringBuilder();
        report.AppendLine(namesOnly ? "NAME COMPARISON ONLY · Physical IDs from the capture were ignored."
            : "CURRENT CATALOG · The historical page or index may have changed.");
        report.AppendLine($"{server} / {connection.Database} (database ID {dbid})");
        if (!namesOnly && target.PageId.HasValue)
        {
            cmd.CommandText = """
                SELECT object_id, index_id, partition_id, page_type_desc
                FROM sys.dm_db_page_info(DB_ID(), @file, @page, 'DETAILED')
                """;
            cmd.Parameters.Add("@file", SqlDbType.Int).Value = target.FileId!.Value;
            cmd.Parameters.Add("@page", SqlDbType.Int).Value = target.PageId.Value;
            await using var page = await cmd.ExecuteReaderAsync(token).ConfigureAwait(false);
            if (!await page.ReadAsync(token).ConfigureAwait(false) || page.IsDBNull(0) || page.IsDBNull(1) || page.IsDBNull(2))
                throw new InvalidOperationException("No current object, index and partition mapping is visible for that page.");
            int current = Convert.ToInt32(page[0]);
            if (obj.HasValue && obj != current) throw new InvalidOperationException("Page object ID differs from the captured ID.");
            obj = current;
            index = Convert.ToInt32(page[1]);
            partition = Convert.ToInt64(page[2]);
            report.AppendLine($"Page {target.FileId}:{target.PageId} · {page[3]} · current object {obj}, index {index}, partition {partition}");
        }

        cmd.Parameters.Clear();
        cmd.CommandText = Catalog;
        void Parameter(string name, SqlDbType type, object? value) =>
            cmd.Parameters.Add(name, type, type == SqlDbType.NVarChar ? 4000 : 0).Value = value ?? DBNull.Value;
        Parameter("@obj", SqlDbType.Int, obj);
        Parameter("@hobt", SqlDbType.BigInt, namesOnly ? null : target.HobtId);
        Parameter("@partition", SqlDbType.BigInt, partition);
        Parameter("@idx", SqlDbType.Int, index);
        Parameter("@schema", SqlDbType.NVarChar, target.Schema);
        Parameter("@table", SqlDbType.NVarChar, target.Table);
        Parameter("@indexName", SqlDbType.NVarChar, target.Resource.IndexName);

        await using var rows = await cmd.ExecuteReaderAsync(token).ConfigureAwait(false);
        string? last = null;
        while (await rows.ReadAsync(token).ConfigureAwait(false))
        {
            string identity = $"{rows[2]}:{rows[3]}:{rows[11]}";
            if (last != identity)
            {
                last = identity;
                report.AppendLine().AppendLine($"{rows[0]}.{rows[1]} · object ID {rows[2]}");
                report.AppendLine($"Index {rows[3]} · {rows[4]} · {rows[5]}");
                report.AppendLine($"Unique {rows[6]} · Primary key {rows[7]} · Disabled {rows[8]}");
                if (!rows.IsDBNull(9)) report.AppendLine($"Filter: {rows[9]}");
                report.AppendLine($"Partition {rows[10]} · ID {rows[11]} · HoBT {rows[12]}");
            }
            if (rows.IsDBNull(16)) continue;
            string role = rows.GetBoolean(15) ? "INCLUDE" : Convert.ToInt32(rows[13]) == 0 ? "Column" :
                $"Key {rows[13]} {(rows.GetBoolean(14) ? "DESC" : "ASC")}";
            report.AppendLine($"    {role}   {rows[16]}");
        }
        if (last == null)
        {
            report.AppendLine("No consistent visible match. Check permissions, names, index rebuilds and page reuse.");
            if (namesOnly && target.Resource.IndexName != null)
            {
                await rows.CloseAsync().ConfigureAwait(false);
                cmd.CommandText = """
                    SELECT i.name, i.type_desc, i.is_primary_key
                    FROM sys.indexes i JOIN sys.objects o ON i.object_id = o.object_id
                    JOIN sys.schemas s ON o.schema_id = s.schema_id
                    WHERE o.name = @table AND s.name = @schema AND i.name IS NOT NULL
                    ORDER BY i.index_id
                    """;
                await using var candidates = await cmd.ExecuteReaderAsync(token).ConfigureAwait(false);
                while (await candidates.ReadAsync(token).ConfigureAwait(false))
                {
                    report.AppendLine($"Different index name · candidate only: {candidates[0]} · {candidates[1]} · primary key {candidates[2]}");
                }
            }
        }
        return report.ToString();
    }
}
