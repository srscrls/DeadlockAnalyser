using System.Data;
using Microsoft.Data.SqlClient;

namespace DeadlockAnalyser.Infrastructure.SqlServer.Resources;

internal static class KeyLookupQueryBuilder
{
    // A row has a different lock hash in each index. Force the verified access path
    // for both projections. INDEX(0) selects the heap for RID lookups.
    internal static void Configure(SqlCommand cmd, IndexMetadata metadata, string lockResource, bool fullRow)
    {
        cmd.CommandTimeout = 10;
        var projection = fullRow || metadata.IsHeap ? "*" : string.Join(", ", metadata.Keys);
        var restriction = metadata.Filter == null ? "" : $"({metadata.Filter}) AND ";
        if (metadata.Partition != null)
        {
            restriction += metadata.Partition + " AND ";
            cmd.Parameters.Add("@partition", SqlDbType.Int).Value = metadata.PartitionNumber;
        }
        cmd.Parameters.Add("@lockResource", SqlDbType.VarChar, 32).Value = lockResource;
        var recompile = restriction.Length == 0 ? "" : ", RECOMPILE";
        cmd.CommandText = $"""
            SET ANSI_NULLS, ANSI_PADDING, ANSI_WARNINGS, ARITHABORT, CONCAT_NULL_YIELDS_NULL, QUOTED_IDENTIFIER ON;
            SET NUMERIC_ROUNDABORT OFF;
            SELECT TOP (2) {projection} FROM {metadata.Table} WITH (INDEX({metadata.Index}))
            WHERE {restriction}%%lockres%% = @lockResource
            OPTION (MAXDOP 1{recompile})
            """;
    }
}
