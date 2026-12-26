using System.Data;
using System.Data.Common;
using DeadlockAnalyser.Core.Resources;
using DeadlockAnalyser.Core.Resources.Keys;
using Microsoft.Data.SqlClient;

namespace DeadlockAnalyser.Infrastructure.SqlServer.Resources;

internal static class IndexMetadataReader
{
    private static readonly string Verify = SqlText.Read("GetIndexMetadata");

    internal static async Task<(IndexMetadata? Metadata, string? Failure)> ReadAsync(
        SqlConnection connection, ResourceLocator target, CancellationToken token)
    {
        using var cmd = connection.CreateCommand();
        cmd.CommandTimeout = 10;
        cmd.CommandText = Verify;
        cmd.Parameters.Add("@db", SqlDbType.Int).Value = target.DatabaseId!.Value;
        cmd.Parameters.Add("@hobt", SqlDbType.BigInt).Value = target.HobtId!.Value;
        cmd.Parameters.Add("@object", SqlDbType.Int).Value = (object?)target.ObjectId ?? DBNull.Value;
        cmd.Parameters.Add("@schema", SqlDbType.NVarChar, 4000).Value = target.Schema;
        cmd.Parameters.Add("@table", SqlDbType.NVarChar, 4000).Value = target.Table;
        cmd.Parameters.Add("@index", SqlDbType.NVarChar, 4000).Value = target.Resource.Type == "ridlock" ? DBNull.Value : target.Resource.IndexName!;
        await using var catalog = await cmd.ExecuteReaderAsync(token).ConfigureAwait(false);
        return await ReadCatalogAsync(catalog, token).ConfigureAwait(false);
    }

    internal static async Task<(IndexMetadata? Metadata, string? Failure)> ReadCatalogAsync(
        DbDataReader catalog, CancellationToken token)
    {
        const string missing = "No verified match. Check database ID, HoBT, table, index and permissions. Requires a heap or a rowstore table with a clustered index.";
        if (!await catalog.ReadAsync(token).ConfigureAwait(false)) return (null, missing);
        // %%lockres%% can scan the entire partition, even when returning a single row.
        if ((long)catalog["EstimatedRows"] > 100_000)
            return (null, "Lookup skipped. The index partition exceeds the 100,000 estimated row scan limit.");

        // Use the partition scheme of the captured index even for nonaligned indexes.
        string? partition = null;
        if (catalog["FunctionId"] is not DBNull)
        {
            if (catalog["QuotedFunction"] is not string function || catalog["QuotedPartitionColumn"] is not string column)
                return (null, "Partition metadata is unavailable.");
            partition = $"$PARTITION.{function}({column}) = @partition";
        }
        string? filter = null;
        if ((bool)catalog["HasFilter"])
        {
            filter = IndexFilter.Predicate(catalog["FilterDefinition"] as string);
            if (filter == null)
                return (null, "Filtered index lookup skipped. The filter definition is unavailable or unsupported.");
        }

        var table = $"{catalog["QuotedSchema"]}.{catalog["QuotedTable"]}";
        int number = (int)catalog["PartitionNumber"];
        int access = (int)catalog["AccessIndexId"];
        if (access == 0)
            return (new(table, "0", [], false, false, null, filter, partition, number), null);

        var index = (string)catalog["QuotedIndex"];
        int baseIndex = (int)catalog["BaseIndexId"];
        bool nonUnique = baseIndex == 1 && !(bool)catalog["BaseIsUnique"];
        bool hasLocator = baseIndex == 0, hasAccessKey = false;
        var keys = new List<string>();
        string? indexColumns = null;
        // Access keys come first. SQL Server may omit implicit clustered locators
        // or repeat a column that already appears in the nonclustered key.
        do
        {
            int columnIndex = (int)catalog["ColumnIndexId"];
            hasAccessKey |= columnIndex == access;
            hasLocator |= columnIndex == 1;
            indexColumns ??= catalog["IndexColumns"] as string;
            var key = (string)catalog["QuotedColumn"];
            if (!keys.Contains(key)) keys.Add(key);
        } while (await catalog.ReadAsync(token).ConfigureAwait(false));

        if (!hasAccessKey || !hasLocator) return (null, missing);
        return (new(table, index, keys, nonUnique, access == 1, indexColumns, filter, partition, number), null);
    }
}
