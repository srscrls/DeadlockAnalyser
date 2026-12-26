using DeadlockAnalyser.Core.Models;

namespace DeadlockAnalyser.Core.Comparison;

public sealed class Snapshot(int number, DeadlockGraph graph)
{
    public DeadlockGraph Graph { get; } = graph;
    public int Number { get; } = number;
    public List<string> Sources { get; } = [];
    public string Label => $"#{Number}   {Sources[0]}";
    public Pattern[] Patterns { get; } = Features(graph).Distinct().ToArray();

    private static IEnumerable<Pattern> Features(DeadlockGraph graph)
    {
        foreach (var p in graph.Processes)
        {
            if (p.Attributes.TryGetValue("currentdbname", out var db)) yield return new("Database", db);
            foreach (var f in p.Frames)
                if (!string.IsNullOrWhiteSpace(f.Procedure) && f.Procedure is not ("unknown" or "adhoc"))
                {
                    yield return new("Procedure", f.Procedure);
                    if (graph.Victims.Contains(p.Id)) yield return new("Victim stack", f.Procedure);
                }
        }

        var signature = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var r in graph.Resources)
        {
            if (r.ObjectName != null) yield return new("Object", r.ObjectName);
            if (r.IndexName != null) yield return new("Index", $"{r.ObjectName} / {r.IndexName}");
            if (r.IsExchange)
            {
                yield return new("Exchange", r.WaitType ?? "Unspecified");
                signature.Add($"Exchange {r.WaitType}");
                continue;
            }
            static string Modes(LockRequest[] requests) => string.Join(", ", requests
                .Select(q => (q.Mode ?? "?") + (q.RequestType == null ? "" : $" ({q.RequestType})"))
                .Distinct().Order(StringComparer.Ordinal));
            var dependency = $"{r.Type} · {r.ObjectName ?? "unnamed"} {r.IndexName} · {Modes(r.Waiters)} → {Modes(r.Owners)}";
            yield return new("Request → owner", dependency);
            signature.Add(dependency);
        }
        if (signature.Count > 0) yield return new("Resource profile", string.Join(" | ", signature));
    }
}
