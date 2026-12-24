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
            throw new ArgumentException("Enter a server, database, schema and procedure name.");
        var settings = new SqlConnectionStringBuilder
        {
            DataSource = server, InitialCatalog = database, IntegratedSecurity = true,
            Encrypt = SqlConnectionEncryptOption.Mandatory, TrustServerCertificate = server == "lpc:localhost",
            ApplicationName = "DeadlockAnalyser", ConnectTimeout = 8
        };
        await using var connection = new SqlConnection(settings.ConnectionString);
        await connection.OpenAsync(token).ConfigureAwait(false);
        using var cmd = connection.CreateCommand();
        cmd.CommandTimeout = 15;
        cmd.CommandText = """
            SELECT OBJECT_DEFINITION(p.object_id)
            FROM sys.all_objects AS p
            JOIN sys.schemas AS s ON s.schema_id = p.schema_id
            WHERE s.name = @schema AND p.name = @procedure AND p.type IN ('P', 'TR')
            """;
        cmd.Parameters.Add("@schema", SqlDbType.NVarChar, 128).Value = schema;
        cmd.Parameters.Add("@procedure", SqlDbType.NVarChar, 128).Value = name;
        return await cmd.ExecuteScalarAsync(token).ConfigureAwait(false) as string
            ?? throw new InvalidOperationException("No visible definition. Check the database, schema, procedure name, encryption and VIEW DEFINITION permission.");
    }
}
