using DeadlockAnalyser.Core;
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

    public static async Task<string> ReadAsync(string server, string database, string schema, string name, CancellationToken token, int? expectedId = null)
    {
        if (string.IsNullOrWhiteSpace(server) || new[] { database, schema, name }.Any(s => string.IsNullOrWhiteSpace(s) || s.Length > 128))
            throw new ArgumentException("Enter a server, database, schema and object name.");
        await using var connection = Connect(server, database);
        await connection.OpenAsync(token).ConfigureAwait(false);
        using var cmd = connection.CreateCommand();
        cmd.CommandTimeout = 15;
        cmd.CommandText = """
            SELECT OBJECT_DEFINITION(p.object_id)
            FROM sys.all_objects AS p
            JOIN sys.schemas AS s ON s.schema_id = p.schema_id
            WHERE (@expectedId IS NULL OR DB_ID()=@expectedId) AND s.name = @schema AND p.name = @objectName AND p.type IN ('P', 'TR', 'FN', 'IF', 'TF', 'V')
            """;
        cmd.Parameters.Add("@expectedId", SqlDbType.Int).Value = (object?)expectedId ?? DBNull.Value;
        cmd.Parameters.Add("@schema", SqlDbType.NVarChar, 128).Value = schema;
        cmd.Parameters.Add("@objectName", SqlDbType.NVarChar, 128).Value = name;
        return await cmd.ExecuteScalarAsync(token).ConfigureAwait(false) as string
            ?? throw new InvalidOperationException("No visible definition. Check the database, schema, object name, encryption and VIEW DEFINITION permission.");
    }

    internal static SqlConnection Connect(string server, string database)
    {
        var settings = new SqlConnectionStringBuilder
        {
            DataSource = server, InitialCatalog = database, IntegratedSecurity = true,
            Encrypt = SqlConnectionEncryptOption.Mandatory, TrustServerCertificate = server == "lpc:localhost",
            ApplicationName = "DeadlockAnalyser", ConnectTimeout = 8
        };
        return new SqlConnection(settings.ConnectionString);
    }

    internal static async Task<Dictionary<string, SqlSource>> DependenciesAsync(
        string server, string database, string schema, string name, CancellationToken token, int? expectedId = null, string? captured = null)
    {
        await using var connection = Connect(server, database);
        await connection.OpenAsync(token).ConfigureAwait(false);
        using var cmd = connection.CreateCommand();
        cmd.CommandTimeout = 8;
        cmd.CommandText = """
            DECLARE @nodes TABLE (id int PRIMARY KEY, depth int);
            INSERT @nodes SELECT object_id, 0 FROM sys.objects
            WHERE (@expectedId IS NULL OR DB_ID()=@expectedId) AND schema_id = SCHEMA_ID(@schema) AND name = @objectName;
            DECLARE @depth int = 0;
            WHILE @depth < 33
            BEGIN
                INSERT @nodes
                SELECT DISTINCT d.object_id, @depth + 1
                FROM @nodes n
                JOIN sys.sql_expression_dependencies e ON e.referencing_id = n.id
                JOIN sys.objects d ON d.object_id = e.referenced_id
                WHERE n.depth = @depth AND d.type IN ('V','IF','U')
                  AND NOT EXISTS (SELECT 1 FROM @nodes seen WHERE seen.id = d.object_id);
                IF @@ROWCOUNT = 0 BREAK;
                SET @depth += 1;
            END;
            SELECT SCHEMA_NAME(d.schema_id), d.name, d.type, OBJECT_DEFINITION(d.object_id)
            FROM @nodes n JOIN sys.objects d ON n.id = d.object_id WHERE n.depth > 0;
            """;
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