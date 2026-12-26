using DeadlockAnalyser.Core.Models;

namespace DeadlockAnalyser.Core.Overview;

public record WaitRow(ProcessDetails Worker, long? Milliseconds, string Held, string Waiting)
{
    public string Procedure => Worker.Process.Frames.FirstOrDefault()?.Procedure ?? "—";
    public string? BatchStart => Worker.Process.Attributes.GetValueOrDefault("lastbatchstarted");
    public string? TransactionStart => Worker.Process.Attributes.GetValueOrDefault("lasttranstarted");
    public double BarWidth { get; init; }

    public static WaitRow[] Build(GraphDetails graph)
    {
        var rows = LockRow.Build(graph).Select(row =>
        {
            static string List(LockEntry[] entries) => string.Join("\n", entries
                .Select(e => Describe(e.Resource.Resource, e.Link)).Distinct().DefaultIfEmpty("None reported"));
            return new WaitRow(row.Worker, long.TryParse(row.Worker.WaitTime, out long ms) && ms >= 0 ? ms : null,
                List(row.Held), List(row.Requested));
        }).ToArray();
        double max = Math.Max(1, rows.Max(r => r.Milliseconds) ?? 0);
        return rows.OrderByDescending(r => r.Milliseconds)
            .Select(r => r with { BarWidth = 170 * ((r.Milliseconds ?? 0) / max) }).ToArray();
    }

    private static string Describe(Resource r, RequestDetails q)
    {
        if (r.IsExchange)
            return $"Exchange {r.Id} · node {r.NodeId} · {r.WaitType} · {q.Activity}";
        var mode = q.Request.Mode switch
        {
            "S" => "S (Shared)", "X" => "X (Exclusive)", "U" => "U (Update)",
            "IS" => "IS (Intent shared)", "IX" => "IX (Intent exclusive)",
            "SIX" => "SIX (Shared with intent exclusive)", "Sch-S" => "Sch-S (Schema stability)",
            "Sch-M" => "Sch-M (Schema modification)", var other => other ?? "Mode unavailable"
        };
        var page = r.Attributes.TryGetValue("pageid", out var id)
            ? $"Page {r.Attributes.GetValueOrDefault("fileid")}:{id}" : null;
        return string.Join(" · ", new[] { mode, r.Type, r.ObjectName, r.IndexName, page, r.Id, q.Request.RequestType }
            .Where(s => !string.IsNullOrWhiteSpace(s)));
    }
}
