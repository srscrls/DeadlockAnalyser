using Microsoft.Data.SqlClient;
using System.Data;

namespace DeadlockAnalyser;

public static class ProcedureReader
{
    internal static bool Named(DeadlockAnalyser.Core.Frame frame) =>
        !string.IsNullOrWhiteSpace(frame.Procedure) &&
        !string.Equals(frame.Procedure, "adhoc", StringComparison.OrdinalIgnoreCase) &&
        !string.Equals(frame.Procedure, "unknown", StringComparison.OrdinalIgnoreCase);

    internal static (string Database, string Schema, string Name) Address(DeadlockAnalyser.Core.ProcessDetails worker, DeadlockAnalyser.Core.Frame frame)
    {
        var parts = (frame.Procedure ?? "").Split('.').Select(p => p.Trim('[',']','"')).Reverse().ToArray();
        var db = parts.ElementAtOrDefault(2);
        if (db == null || Guid.TryParse(db, out _)) db = worker.Process.Attributes.GetValueOrDefault("currentdbname");
        return (db ?? "", parts.ElementAtOrDefault(1) ?? "dbo", parts[0]);
    }

    public static async Task<string> ReadAsync(string server, string database, string schema, string name, CancellationToken token)
    {
        if (string.IsNullOrWhiteSpace(server) || new[] { database, schema, name }.Any(s => string.IsNullOrWhiteSpace(s) || s.Length > 128))
            throw new ArgumentException("Enter a server, database, schema and object name.");
        await using var connection = Connect(server, database);        await connection.OpenAsync(token).ConfigureAwait(false);
        using var cmd = connection.CreateCommand();
        cmd.CommandTimeout = 15;
        cmd.CommandText = """
            SELECT OBJECT_DEFINITION(p.object_id)
            FROM sys.all_objects AS p
            JOIN sys.schemas AS s ON s.schema_id = p.schema_id
            WHERE s.name = @schema AND p.name = @objectName AND p.type IN ('P', 'TR', 'FN', 'IF', 'TF', 'V')
            """;
        cmd.Parameters.Add("@schema", SqlDbType.NVarChar, 128).Value = schema;
        cmd.Parameters.Add("@objectName", SqlDbType.NVarChar, 128).Value = name;
        return await cmd.ExecuteScalarAsync(token).ConfigureAwait(false) as string
            ?? throw new InvalidOperationException("No visible definition. Check the database, schema, object name, encryption and VIEW DEFINITION permission.");
    }

    private static SqlConnection Connect(string server, string database)
    {
        var settings = new SqlConnectionStringBuilder
        {
            DataSource = server, InitialCatalog = database, IntegratedSecurity = true,
            Encrypt = SqlConnectionEncryptOption.Mandatory, TrustServerCertificate = server == "lpc:localhost",
            ApplicationName = "DeadlockAnalyser", ConnectTimeout = 8
        };
        return new SqlConnection(settings.ConnectionString);
    }

    internal static async Task<List<DeadlockAnalyser.Core.SqlDependency>> DependenciesAsync(
        string server, string database, string schema, string name, CancellationToken token)
    {
        await using var connection = Connect(server, database);
        await connection.OpenAsync(token).ConfigureAwait(false);
        using var cmd = connection.CreateCommand();
        cmd.CommandTimeout = 8;
        cmd.CommandText = """
            WITH edges AS (
                SELECT DISTINCT referencing_id, referenced_id
                FROM sys.sql_expression_dependencies
                WHERE referenced_id IS NOT NULL
            )
            SELECT SCHEMA_NAME(d.schema_id), d.name, d.type, OBJECT_DEFINITION(d.object_id),
                   SCHEMA_NAME(t.schema_id), t.name
            FROM sys.objects p
            JOIN edges a ON a.referencing_id = p.object_id
            JOIN sys.objects d ON d.object_id = a.referenced_id AND d.type IN ('V','IF')
            JOIN edges b ON b.referencing_id = d.object_id
            JOIN sys.tables t ON t.object_id = b.referenced_id
            WHERE p.schema_id = SCHEMA_ID(@schema) AND p.name = @objectName
            """;
        cmd.Parameters.Add("@schema", SqlDbType.NVarChar, 128).Value = schema;
        cmd.Parameters.Add("@objectName", SqlDbType.NVarChar, 128).Value = name;
        using var reader = await cmd.ExecuteReaderAsync(token).ConfigureAwait(false);
        List<DeadlockAnalyser.Core.SqlDependency> rows = [];
        while (await reader.ReadAsync(token).ConfigureAwait(false))
            if (!reader.IsDBNull(3))
                rows.Add(new(database, reader.GetString(0), reader.GetString(1), reader.GetString(2) == "IF",
                    reader.GetString(3), reader.GetString(4), reader.GetString(5)));
        return rows;
    }

}