using DeadlockAnalyser.Core.Cycles;
using DeadlockAnalyser.Core.Overview;

namespace DeadlockAnalyser.Core.Analysis;

public record CycleAnalysis(string Title, string Explanation, string Evidence, string Recommendations)
{
    public static CycleAnalysis Analyse(CycleStep[] path)
    {
        var (flags, reasons, advice) = DetailedCycleAdvice.Build(path);
        var workers = path.Select(s => s.Waiter.Participant!).ToArray();
        var sessions = workers.Select(p => p.Process.Spid).Distinct().ToArray();
        var victims = workers.Where(p => p.IsVictim).Select(Name).ToArray();
        var summary = $"{path.Length} workers" + (sessions.Contains(null) ? "" : $" across {sessions.Length} session(s)") +
            " form a circular wait. " + (victims.Length == 0 ? "No listed victim on this path." : "Victim on this path: " + string.Join(", ", victims) + ".");
        return new(string.Join(" + ", flags) + " cycle", summary + "\n\n" + string.Join("\n\n", reasons),
            string.Join("\n\n", path.Select((s, i) => Describe(s, i + 1))),
            string.Join("\n\n", advice.Select((text, i) => $"{i + 1}. {text}")));
    }

    private static string Name(ProcessDetails p) =>
        $"SPID {p.Process.Spid ?? "?"} / ECID {p.Process.Ecid ?? "?"} ({p.Process.Id})";

    private static string Describe(CycleStep s, int number)
    {
        var p = s.Waiter.Participant!;
        var r = s.Resource.Resource;
        var frame = p.Process.Frames.FirstOrDefault();
        string label = string.Join(" · ", new[] { r.Type, r.ObjectName, r.IndexName, r.Id }.OfType<string>());
        var detail = r.IsExchange
            ? $"Node {r.NodeId ?? "?"} · {r.WaitType} · waiter {s.Waiter.Activity ?? "?"} · owner {s.Owner.Activity ?? "?"}"
            : $"Requested {s.Waiter.Request.Mode ?? "?"} ({s.Waiter.Request.RequestType ?? "unspecified"}) · owner entries " +
              string.Join(", ", CycleFacts.Owners(s).Select(o => $"{o.Mode ?? "?"} ({o.RequestType ?? "owner"})").Distinct());
        var source = frame == null ? "No execution frame" : $"{frame.Procedure ?? "Ad hoc"} · line {frame.Line ?? "?"}";
        return $"{number}. {Name(p)} → {Name(s.Owner.Participant!)}\n{label}\n{detail}\n{source}";
    }
}
