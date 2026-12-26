using System.Data.Common;
using System.Globalization;
using DeadlockAnalyser.Core.Resources.Keys;

namespace DeadlockAnalyser.Infrastructure.SqlServer.Resources;

internal static class KeyRecordResultReader
{
    internal static async Task<(KeyCandidate? Key, string Report, Dictionary<string, string> Columns)> ReadAsync(
        DbDataReader rows, IndexMetadata metadata, string? hash, string? rid, CancellationToken token)
    {
        var keys = metadata.Keys;
        if (!await rows.ReadAsync(token).ConfigureAwait(false))
            return (null, "No current match. The row may have changed, been deleted or be invisible to this login.", []);
        var fields = new List<string>();
        var columns = new Dictionary<string, string>(StringComparer.Ordinal);
        var keyFields = new Dictionary<string, string>(StringComparer.Ordinal);
        for (int i = 0; i < rows.FieldCount; i++)
        {
            string value = rows[i] switch
            {
                DBNull => "NULL",
                byte[] bytes => $"[{bytes.Length} bytes]",
                var v => Convert.ToString(v, CultureInfo.InvariantCulture) ?? ""
            };
            var name = rows.GetName(i);
            var quoted = "[" + name.Replace("]", "]]") + "]";
            columns[name] = rows[i] is byte[] bytesValue ? "0x" + Convert.ToHexString(bytesValue) : value;
            fields.Add($"{name} = {(value.Length > 500 ? value[..500] + "…" : value)}");
            if (keys.Contains(quoted)) keyFields[quoted] = $"{name} = {columns[name]}";
        }
        if (await rows.ReadAsync(token).ConfigureAwait(false))
            return (null, "Multiple rows match the lock resource. The record cannot be identified uniquely.", []);
        if (rid != null)
            return (new KeyCandidate($"RID {rid}"), $"Current heap row at {rid}. Physical slots can be reused.", columns);
        if (keys.Any(k => !keyFields.ContainsKey(k))) return (null, "The key columns have changed. Resolve keys again.", []);
        // A duplicate clustered value alone cannot identify the row. Both reads use
        // the captured hash and reject multiple matches before exposing a candidate.
        var candidate = new KeyCandidate(string.Join(" · ", keys.Select(k => keyFields[k])),
            metadata.NonUniqueClustered ? hash : null, metadata.NonUniqueClustered && metadata.ClusteredAccess, metadata.IndexColumns);
        return (candidate, $"One current candidate · {metadata.Table} · {metadata.Index} · ({hash})\nKey columns: {string.Join(", ", keys)}\n" +
            "A hash match cannot prove historical identity. Data may have changed.\n\n" +
            string.Join("\n", fields), columns);
    }
}
