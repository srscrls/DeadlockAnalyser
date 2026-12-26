using DeadlockAnalyser.Core.Cycles;
using DeadlockAnalyser.Core.Models;
using DeadlockAnalyser.Core.Resources.Keys;

namespace DeadlockAnalyser.Core.Overview;

public sealed record LockRow(ProcessDetails Worker, LockEntry[] Held, LockEntry[] Requested)
{
    public bool ShowVictim { get; init; } = Worker.IsVictim;
    public static string Identity(ProcessDetails p) => $"SPID {p.Process.Spid ?? "?"}" +
        (p.Process.Ecid is null or "0" ? "" : $" / ECID {p.Process.Ecid}");
    public static string ShortName(string name)
    {
        int dot = name.IndexOf('.');
        return dot == 36 && Guid.TryParse(name[..dot], out _) ? name[(dot + 1)..] : name;
    }
    public string DisplayProcedure => Worker.DisplayProcedure;
    public string Session => Identity(Worker);
    public string Procedure => Worker.Procedure;
    public string Preview => Worker.Preview;
    public string Duration => Worker.WaitTime is { } ms ? $"{ms} ms" : "Wait unknown";

    public static LockRow[] Build(GraphDetails graph, CycleStep[]? path = null,
        IReadOnlyDictionary<int, KeyCandidate>? keyValues = null)
    {
        var entries = graph.Resources.SelectMany((r, i) => r.Requests.Select(q => new LockEntry(i + 1, r, q)
                { Candidate = keyValues?.GetValueOrDefault(i + 1) }))
            .ToLookup(e => e.Link.Request.ProcessId);
        IEnumerable<ProcessDetails> workers = graph.Processes.OrderByDescending(p => p.IsVictim);
        var active = path?.SelectMany(s => new[] { s.Waiter, s.Owner }).ToHashSet<RequestDetails>(ReferenceEqualityComparer.Instance);
        if (path != null)
        {
            int start = Math.Max(0, Array.FindIndex(path, s => s.Waiter.Participant!.IsVictim));
            workers = path.Skip(start).Concat(path.Take(start)).Select(s => s.Waiter.Participant!);
        }
        return workers.Select(p =>
        {
            var items = entries[p.Process.Id].Where(e => active == null || active.Contains(e.Link))
                .Select(e => e with { Active = active }).DistinctBy(e => (e.Number, e.Link.Role, e.Mode, e.Link.Request.RequestType)).ToArray();
            return new LockRow(p, items.Where(e => !e.Pending).ToArray(), items.Where(e => e.Pending).ToArray());
        }).ToArray();
    }
}
