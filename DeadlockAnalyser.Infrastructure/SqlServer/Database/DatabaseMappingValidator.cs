using System.Data;
using DeadlockAnalyser.Core.Interfaces;
using DeadlockAnalyser.Core.Models;
using DeadlockAnalyser.Core.Resources;
using DeadlockAnalyser.Infrastructure.SqlServer.Connections;

namespace DeadlockAnalyser.Infrastructure.SqlServer.Database;

public sealed class DatabaseMappingValidator(ISqlConnectionFactory connections) : IDatabaseMappingValidator
{
    public async Task<DatabaseMapping> ValidateAsync(string server, string target, ResourceLocator[] resources, CancellationToken token)
    {
        if (!DatabaseMapping.CanMap(resources))
            throw new ArgumentException("Select one captured database with object or HoBT metadata.");
        if (target.Length is 0 or > 128) throw new ArgumentException("Choose a restored database.");
        await using var connection = connections.Connect(server, target);
        await connection.OpenAsync(token);
        using var cmd = connection.CreateCommand();
        cmd.CommandTimeout = 10;
        cmd.CommandText = SqlText.Read("GetDatabaseId");
        int id = Convert.ToInt32(await cmd.ExecuteScalarAsync(token));
        if (id <= 4) throw new InvalidOperationException("Choose a user database.");
        var first = resources.First(r => r.DatabaseId != null);
        var mapping = new DatabaseMapping(first.Database!, first.DatabaseId!.Value, server, target, id);
        cmd.CommandText = SqlText.Read("ValidateDatabaseMapping");
        foreach (var r in resources.Where(r => r.DatabaseId != null && (r.HobtId != null || r.ObjectId != null))
            .DistinctBy(r => (r.HobtId, r.ObjectId, r.Schema, r.Table, r.Resource.IndexName)))
        {
            mapping.Resolve(r, server);
            cmd.Parameters.Clear();
            cmd.Parameters.Add("@hobt", SqlDbType.BigInt).Value = (object?)r.HobtId ?? DBNull.Value;
            cmd.Parameters.Add("@obj", SqlDbType.Int).Value = (object?)r.ObjectId ?? DBNull.Value;
            cmd.Parameters.Add("@schema", SqlDbType.NVarChar, 4000).Value = (object?)r.Schema ?? DBNull.Value;
            cmd.Parameters.Add("@table", SqlDbType.NVarChar, 4000).Value = (object?)r.Table ?? DBNull.Value;
            cmd.Parameters.Add("@index", SqlDbType.NVarChar, 4000).Value = (object?)r.Resource.IndexName ?? DBNull.Value;
            if (await cmd.ExecuteScalarAsync(token) == null)
                throw new InvalidOperationException($"No matching metadata for {r.Resource.ObjectName} {r.Resource.IndexName}. Check the backup and permissions.");
        }
        token.ThrowIfCancellationRequested();
        return mapping;
    }
}
