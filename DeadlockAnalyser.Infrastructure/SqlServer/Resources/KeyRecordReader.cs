using DeadlockAnalyser.Core.Interfaces;
using DeadlockAnalyser.Core.Models;
using DeadlockAnalyser.Core.Resources.Keys;
using DeadlockAnalyser.Core.Resources;
using DeadlockAnalyser.Infrastructure.SqlServer.Connections;

namespace DeadlockAnalyser.Infrastructure.SqlServer.Resources;

public sealed class KeyRecordReader(ISqlConnectionFactory connections) : IKeyRecordReader
{
    public async Task<(KeyCandidate? Key, string Report, Dictionary<string, string> Columns)> ReadAsync(string server, string database,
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
        await using var connection = connections.Connect(server, database);
        await connection.OpenAsync(token).ConfigureAwait(false);
        var (metadata, failure) = await IndexMetadataReader.ReadAsync(connection, target, token).ConfigureAwait(false);
        if (metadata == null) return (null, failure!, []);

        using var cmd = connection.CreateCommand();
        KeyLookupQueryBuilder.Configure(cmd, metadata, rid ?? $"({hash})", fullRow);
        await using var rows = await cmd.ExecuteReaderAsync(token).ConfigureAwait(false);
        return await KeyRecordResultReader.ReadAsync(rows, metadata, hash, rid, token).ConfigureAwait(false);
    }
}
