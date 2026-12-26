using System.Data;
using DeadlockAnalyser.Core.Interfaces;
using DeadlockAnalyser.Core.Sources;
using DeadlockAnalyser.Infrastructure.SqlServer.Connections;

namespace DeadlockAnalyser.Infrastructure.SqlServer.Definitions;

public sealed class SqlDependencyReader(ISqlConnectionFactory connections) : ISqlDependencyReader
{
    public async Task<Dictionary<string, SqlSource>> DependenciesAsync(
        string server, string database, string schema, string name, CancellationToken token, int? expectedId = null, string? captured = null)
    {
        await using var connection = connections.Connect(server, database);
        await connection.OpenAsync(token).ConfigureAwait(false);
        using var cmd = connection.CreateCommand();
        cmd.CommandTimeout = 8;
        cmd.CommandText = SqlText.Read("GetDependencies");
        cmd.Parameters.Add("@expectedId", SqlDbType.Int).Value = (object?)expectedId ?? DBNull.Value;
        cmd.Parameters.Add("@schema", SqlDbType.NVarChar, 128).Value = schema;
        cmd.Parameters.Add("@objectName", SqlDbType.NVarChar, 128).Value = name;
        using var reader = await cmd.ExecuteReaderAsync(token).ConfigureAwait(false);
        Dictionary<string, SqlSource> rows = new(StringComparer.OrdinalIgnoreCase);
        while (await reader.ReadAsync(token).ConfigureAwait(false))
        {
            string key = $"{database}.{reader.GetString(0)}.{reader.GetString(1)}";
            var logicalKey = captured == null ? key : $"{captured}.{reader.GetString(0)}.{reader.GetString(1)}";
            rows[logicalKey] = new(reader.GetString(2).Trim() == "U" ? "Table" : "SQL Server",
                reader.IsDBNull(3) ? null : reader.GetString(3), $"{server} / {key}");
        }
        return rows;
    }
}
