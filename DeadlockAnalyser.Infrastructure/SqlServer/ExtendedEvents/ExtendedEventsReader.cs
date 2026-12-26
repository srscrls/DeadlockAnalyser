using System.Data;
using System.Text;
using System.Xml;
using DeadlockAnalyser.Core.Comparison;
using DeadlockAnalyser.Core.Interfaces;
using DeadlockAnalyser.Core.Models;
using DeadlockAnalyser.Infrastructure.SqlServer.Connections;

namespace DeadlockAnalyser.Infrastructure.SqlServer.ExtendedEvents;

public sealed class ExtendedEventsReader(ISqlConnectionFactory connections, IDeadlockXmlReader xmlReader) : IExtendedEventsReader
{
    private static readonly string TargetSql = SqlText.Read("GetEventTarget");

    private static readonly string FilesSql = SqlText.Read("GetEventFiles");

    private static readonly string RingSql = SqlText.Read("GetRingBuffer");

    public async Task<DeadlockImportResult> ReadAsync(string server, bool ring, int days, int limit, CancellationToken token)
    {
        if (days is < 1 or > 365 || limit is < 1 or > 1000 || string.IsNullOrWhiteSpace(server))
            throw new ArgumentException("Enter a server, 1–365 days and 1–1000 events.");
        await using var connection = connections.Connect(server, "master");
        await connection.OpenAsync(token).ConfigureAwait(false);
        using var command = connection.CreateCommand();
        command.CommandTimeout = 45;
        command.Parameters.Add("@target", SqlDbType.NVarChar, 128).Value = ring ? "ring_buffer" : "event_file";
        command.Parameters.Add("@days", SqlDbType.Int).Value = days;
        command.Parameters.Add("@limit", SqlDbType.Int).Value = limit;
        if (!ring)
        {
            command.CommandText = TargetSql;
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
                foreach (var graph in xmlReader.Read(stream, out _, token)) input.Add((source, graph));
            }
            catch (Exception ex) when (ex is XmlException or InvalidDataException)
            {
                notes.Add($"{source} skipped. {ex.Message}");
            }
        }
        if (count == limit) notes.Add($"Reached the {limit}-event limit. Older events may exist.");
        token.ThrowIfCancellationRequested();
        return new(ComparisonBatch.Build(input, token), notes);
    }
}
