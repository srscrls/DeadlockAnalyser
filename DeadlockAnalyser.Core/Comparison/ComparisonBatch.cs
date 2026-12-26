using System.Security.Cryptography;
using System.Text.Json;
using DeadlockAnalyser.Core.Models;

namespace DeadlockAnalyser.Core.Comparison;

public record ComparisonBatch(Snapshot[] Graphs, PatternGroup[] Groups, int Imported)
{
    public static ComparisonBatch Build(IEnumerable<(string Source, DeadlockGraph Graph)> input, CancellationToken token = default)
    {
        var unique = new Dictionary<string, Snapshot>();
        int count = 0;
        foreach (var (source, graph) in input)
        {
            token.ThrowIfCancellationRequested();
            // Keep process IDs, timestamps and SQL for duplicate detection only.
            var key = Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(graph)));
            if (!unique.TryGetValue(key, out var item))
                unique.Add(key, item = new Snapshot(unique.Count + 1, graph));
            item.Sources.Add(source);
            count++;
        }
        token.ThrowIfCancellationRequested();
        var graphs = unique.Values.ToArray();
        var recurring = graphs.SelectMany(g =>
            {
                token.ThrowIfCancellationRequested();
                return g.Patterns.Select(p => (Graph: g, Pattern: p));
            })
            .GroupBy(x => x.Pattern)
            .Where(g => g.Count() > 1)
            .Select(g => new PatternGroup(g.Key.Category, g.Key.Value, g.Select(x => x.Graph).ToArray()))
            .OrderByDescending(g => g.Count).ThenBy(g => g.Category).ThenBy(g => g.Value);
        return new(graphs, [new("All", "All distinct graphs", graphs), .. recurring], count);
    }

    public static IEnumerable<ComparisonField> Compare(Snapshot a, Snapshot b)
    {
        yield return new("Sources", string.Join("\n", a.Sources), string.Join("\n", b.Sources));
        yield return new("Workers", a.Graph.Processes.Length.ToString(), b.Graph.Processes.Length.ToString());
        yield return new("Resources", a.Graph.Resources.Length.ToString(), b.Graph.Resources.Length.ToString());
        yield return new("Victim IDs", string.Join(", ", a.Graph.Victims), string.Join(", ", b.Graph.Victims));
        static string Wait(Snapshot s) => s.Graph.Processes.Max(p =>
            long.TryParse(p.Attributes.GetValueOrDefault("waittime"), out var ms) ? (long?)ms : null)?.ToString() ?? "Unknown";
        yield return new("Max wait (ms)", Wait(a), Wait(b));
        foreach (var category in a.Patterns.Concat(b.Patterns).Select(p => p.Category).Distinct().Where(c => c != "Resource profile"))
        {
            string Values(Snapshot s) => string.Join("\n", s.Patterns.Where(p => p.Category == category)
                .Select(p => p.Value).Order(StringComparer.Ordinal).DefaultIfEmpty("—"));
            yield return new(category, Values(a), Values(b));
        }
    }
}
