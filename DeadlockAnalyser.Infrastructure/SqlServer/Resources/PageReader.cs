using System.Data;
using DeadlockAnalyser.Core.Interfaces;
using DeadlockAnalyser.Core.Models;
using DeadlockAnalyser.Core.Resources.Pages;
using DeadlockAnalyser.Core.Resources;
using DeadlockAnalyser.Infrastructure.SqlServer.Connections;

namespace DeadlockAnalyser.Infrastructure.SqlServer.Resources;

public sealed class PageReader(ISqlConnectionFactory connections) : IPageReader
{
    public async Task<(string Info, List<PageField> Fields)> ReadAsync(
        string server, ResourceLocator target, CancellationToken token)
    {
        if (string.IsNullOrWhiteSpace(server) || string.IsNullOrWhiteSpace(target.Database) ||
            target.DatabaseId is not > 0 || target.FileId is not > 0 || target.PageId is not > 0 ||
            target.HobtId == null && target.ObjectId == null)
            throw new InvalidOperationException("The original server, database, page and owner identifiers are required.");

        await using var connection = connections.Connect(server, target.Database);
        await connection.OpenAsync(token).ConfigureAwait(false);
        using var cmd = connection.CreateCommand();
        cmd.CommandTimeout = 15;
        cmd.CommandText = SqlText.Read("GetDatabaseId");
        int db = Convert.ToInt32(await cmd.ExecuteScalarAsync(token).ConfigureAwait(false));
        if (target.CheckTarget(connection.Database, db) is string error)
            throw new InvalidOperationException(error);

        cmd.CommandText = SqlText.Read("GetPageInformation");
        void Param(string key, SqlDbType type, object? value) =>
            cmd.Parameters.Add(key, type, type == SqlDbType.NVarChar ? 4000 : 0).Value = value ?? DBNull.Value;
        Param("@file", SqlDbType.Int, target.FileId);
        Param("@page", SqlDbType.Int, target.PageId);
        Param("@hobt", SqlDbType.BigInt, target.HobtId);
        Param("@obj", SqlDbType.Int, target.ObjectId);
        Param("@schema", SqlDbType.NVarChar, target.Schema);
        Param("@name", SqlDbType.NVarChar, target.Table);
        Param("@index", SqlDbType.NVarChar, target.Resource.IndexName);
        string info;
        PageOwnership owner;
        await using (var r = await cmd.ExecuteReaderAsync(token).ConfigureAwait(false))
        {
            if (!await r.ReadAsync(token).ConfigureAwait(false))
                throw new InvalidOperationException("No matching data or index page. The page may have moved, been reused or be inaccessible.");
            owner = new(target.FileId.Value, target.PageId.Value, (int)r["ObjectId"], (int)r["IndexId"], (long)r["PartitionId"]);
            info = $"{r["SchemaName"]}.{r["TableName"]} · {r["PageType"]} · {r["SlotCount"]} slots\n" +
                $"Object {owner.ObjectId} · Index {owner.IndexId} {r["IndexName"]} · Partition {owner.PartitionId} · HoBT {r["HobtId"]}";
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

        owner.Verify(fields);
        return (info, fields);
    }
}
