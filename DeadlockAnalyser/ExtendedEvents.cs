using System.Data;
using System.IO;
using System.Text;
using System.Xml;
using DeadlockAnalyser.Core;
using DeadlockAnalyser.Parsing;
using Microsoft.Data.SqlClient;

namespace DeadlockAnalyser;

public record EventImport(ComparisonBatch Batch, List<string> Notes);

public static class ExtendedEvents
{
    private const string TargetSql = """
        SELECT CAST(t.target_data AS xml)
        FROM sys.dm_xe_sessions AS s
        JOIN sys.dm_xe_session_targets AS t ON t.event_session_address = s.address
        WHERE s.name = N'system_health' AND t.target_name = @target
        """;

    private const string FilesSql = """
        SELECT TOP (@limit) timestamp_utc, event_data
        FROM sys.fn_xe_file_target_read_file(@pattern, NULL, NULL, NULL)
        WHERE object_name = N'xml_deadlock_report'
          AND timestamp_utc >= DATEADD(day, -@days, SYSUTCDATETIME())
        ORDER BY timestamp_utc DESC, file_name DESC, file_offset DESC
        """;

    private const string RingSql = """
        DECLARE @data xml = (
        """ + "\n" + TargetSql + "\n" + """
        );
        SELECT @data.value('(/RingBufferTarget/@truncated)[1]', 'int');
        SELECT TOP (@limit) e.value('(@timestamp)[1]', 'datetime2'), CONVERT(nvarchar(max), e.query('.'))
        FROM @data.nodes('/RingBufferTarget/event[@name="xml_deadlock_report"]') AS n(e)
        WHERE e.value('(@timestamp)[1]', 'datetime2') >= DATEADD(day, -@days, SYSUTCDATETIME())
        ORDER BY 1 DESC
        """;

    public static async Task<EventImport> ReadAsync(string server, bool ring, int days, int limit, CancellationToken token)
    {
        if (days is < 1 or > 365 || limit is < 1 or > 1000 || string.IsNullOrWhiteSpace(server))
            throw new ArgumentException("Enter a server, 1–365 days and 1–1000 events.");
        // Local mode is restricted to the default instance over shared memory.
        bool local = server == "lpc:localhost";
        var settings = new SqlConnectionStringBuilder
        {
            DataSource = server, InitialCatalog = "master", IntegratedSecurity = true,
            Encrypt = SqlConnectionEncryptOption.Mandatory, TrustServerCertificate = local,
            ApplicationName = "DeadlockAnalyser", ConnectTimeout = 8
        };
        await using var connection = new SqlConnection(settings.ConnectionString);
        await connection.OpenAsync(token).ConfigureAwait(false);
        using var command = connection.CreateCommand();
        command.CommandTimeout = 45;
        command.Parameters.Add("@target", SqlDbType.NVarChar, 128).Value = ring ? "ring_buffer" : "event_file";
        command.Parameters.Add("@days", SqlDbType.Int).Value = days;
        command.Parameters.Add("@limit", SqlDbType.Int).Value = limit;
        if (!ring)
        {
            command.CommandText = "SELECT x.data.value('(/EventFileTarget/File/@name)[1]', 'nvarchar(4000)') FROM (" +
                TargetSql + ") AS x(data)";
            var file = await command.ExecuteScalarAsync(token).ConfigureAwait(false) as string;
            if (string.IsNullOrEmpty(file)) throw new InvalidOperationException("No active system_health event file is visible.");
            int start = Math.Max(file.LastIndexOf('/'), file.LastIndexOf('\\')) + 1;
            if (!file[start..].StartsWith("system_health_", StringComparison.OrdinalIgnoreCase) ||
                file.StartsWith("https:", StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("Expected standard system_health rollover files on the server. Try the ring buffer.");
            command.Parameters.Add("@pattern", SqlDbType.NVarChar, 4000).Value = file[..start] + "system_health_*.xel";
        }

        command.CommandText = ring ? RingSql : FilesSql;
        var notes = new List<string>();
        var input = new List<(string, DeadlockGraph)>();
        await using var reader = await command.ExecuteReaderAsync(token).ConfigureAwait(false);
        if (ring)
        {
            if (!await reader.ReadAsync(token).ConfigureAwait(false) || reader.IsDBNull(0))
                throw new InvalidOperationException("No active system_health ring buffer is visible.");
            if (reader.GetInt32(0) != 0) notes.Add("Ring buffer truncated. Try retained files for more history.");
            await reader.NextResultAsync(token).ConfigureAwait(false);
        }
        int count = 0;
        while (await reader.ReadAsync(token).ConfigureAwait(false))
        {
            count++;
            string source = $"{server} · {reader.GetDateTime(0):yyyy-MM-dd HH:mm:ss.fff} UTC · event {count}";
            try
            {
                using var stream = new MemoryStream(Encoding.UTF8.GetBytes(reader.GetString(1)));
                foreach (var graph in DeadlockReader.Read(stream)) input.Add((source, graph));
            }
            catch (Exception ex) when (ex is XmlException or InvalidDataException)
            {
                notes.Add($"{source} skipped. {ex.Message}");
            }
        }
        if (count == limit) notes.Add($"Reached the {limit}-event limit. Older events may exist.");
        token.ThrowIfCancellationRequested();
        return new(ComparisonBatch.Build(input), notes);
    }
}
