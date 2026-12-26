using DeadlockAnalyser.Core.Overview;

namespace DeadlockAnalyser.Core.DeadlockWalkthrough;

public sealed record WalkthroughStep(int WorkerIndex, LockEntry Entry, string Description)
{
    // The XML is a snapshot. Present ownership first, then walk the directed cycle.
    public static WalkthroughStep[] Build(LockRow[] cycle)
    {
        var steps = new List<WalkthroughStep>();
        foreach (string role in new[] { "Owner", "Waiter" })
        for (int i = 0; i < cycle.Length; i++)
        {
            var row = cycle[i];
            var entry = row.Held.Concat(row.Requested).Single(e => e.Link.Role == role);
            var target = $"{entry.Reference} · {entry.DisplayName} · {entry.Location}";
            string action;
            if (role == "Owner")
                action = entry.Exchange ? $"is the exchange owner for {target}" :
                    entry.Pending ? $"has a queued {entry.Mode} request on {target}" :
                    $"holds lock {entry.Mode} on {target}";
            else
            {
                string wait = entry.Exchange ? "waits at" :
                    entry.Link.Request.RequestType == "convert" ? $"waits to convert to {entry.Mode} on" :
                    $"waits for {entry.Mode} on";
                action = $"{wait} {target} {entry.PeerSummary}";
            }
            steps.Add(new(i, entry, $"{row.Session} {action}"));
        }
        return steps.ToArray();
    }

    public static LockRow[] Reveal(LockRow[] rows, WalkthroughStep[] steps, int index)
    {
        var shown = steps.Take(index + 1).Select(s => s.Entry).ToHashSet<LockEntry>(ReferenceEqualityComparer.Instance);
        LockEntry[] RevealEntries(LockEntry[] entries) => entries.Where(shown.Contains)
            .Select(e => e with { IsCurrent = ReferenceEquals(e, steps[index].Entry) }).ToArray();
        return rows.Select(r => r with
        {
            Held = RevealEntries(r.Held),
            Requested = RevealEntries(r.Requested),
            ShowVictim = index == steps.Length - 1 && r.Worker.IsVictim
        }).ToArray();
    }
}
