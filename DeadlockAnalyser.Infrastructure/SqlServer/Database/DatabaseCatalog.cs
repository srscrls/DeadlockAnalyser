using DeadlockAnalyser.Core.Interfaces;
using DeadlockAnalyser.Infrastructure.SqlServer.Connections;

namespace DeadlockAnalyser.Infrastructure.SqlServer.Database;

public sealed class DatabaseCatalog(ISqlConnectionFactory connections) : IDatabaseCatalog
{
    public async Task<IReadOnlyList<string>> ListAsync(string server, CancellationToken token)
    {
        await using var connection = connections.Connect(server, "master");
        await connection.OpenAsync(token);
        using var cmd = connection.CreateCommand();
        cmd.CommandText = SqlText.Read("GetDatabases");
        var names = new List<string>();
        await using var reader = await cmd.ExecuteReaderAsync(token);
        while (await reader.ReadAsync(token)) names.Add(reader.GetString(0));
        return names;
    }
}
