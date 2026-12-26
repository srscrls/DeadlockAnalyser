using System.Data;
using DeadlockAnalyser.Core.Interfaces;
using DeadlockAnalyser.Infrastructure.SqlServer.Connections;

namespace DeadlockAnalyser.Infrastructure.SqlServer.Definitions;

public sealed class SqlDefinitionReader(ISqlConnectionFactory connections) : ISqlDefinitionReader
{
    public async Task<string> ReadAsync(string server, string database, string schema, string name, CancellationToken token, int? expectedId = null)
    {
        if (string.IsNullOrWhiteSpace(server) || new[] { database, schema, name }.Any(s => string.IsNullOrWhiteSpace(s) || s.Length > 128))
            throw new ArgumentException("Enter a server, database, schema and object name.");
        await using var connection = connections.Connect(server, database);
        await connection.OpenAsync(token).ConfigureAwait(false);
        using var cmd = connection.CreateCommand();
        cmd.CommandTimeout = 15;
        cmd.CommandText = SqlText.Read("GetObjectDefinition");
        cmd.Parameters.Add("@expectedId", SqlDbType.Int).Value = (object?)expectedId ?? DBNull.Value;
        cmd.Parameters.Add("@schema", SqlDbType.NVarChar, 128).Value = schema;
        cmd.Parameters.Add("@objectName", SqlDbType.NVarChar, 128).Value = name;
        return await cmd.ExecuteScalarAsync(token).ConfigureAwait(false) as string
            ?? throw new InvalidOperationException("No visible definition. Check the database, schema, object name, encryption and VIEW DEFINITION permission.");
    }
}
