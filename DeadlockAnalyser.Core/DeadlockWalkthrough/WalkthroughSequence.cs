using DeadlockAnalyser.Core.Models;
using DeadlockAnalyser.Core.Overview;

namespace DeadlockAnalyser.Core.DeadlockWalkthrough;

// The cycle is rotated into waiter -> owner order by LockRow.Build.
public sealed class WalkthroughSequence(LockRow[] rows)
{
    // A two-worker path can be part of a larger or mixed deadlock.
    public static bool SupportsModal(GraphDetails graph) =>
        graph.Processes.Length == 2 && !graph.Resources.Any(r => r.Resource.IsExchange);

    public WalkthroughStep[] Steps { get; } = WalkthroughStep.Build(rows);
    public int Outcome => Steps.Length;
    public int Count => Outcome + 1;
    public int Blocker(int worker) => (worker + 1) % rows.Length;

    public (int Left, int Right) Pair(int position)
    {
        if (rows.Length == 2) return (0, 1);
        int worker = position == Outcome ? 0 : Steps[position].WorkerIndex;
        return (worker, Blocker(worker));
    }

    public LockEntry? Owner(int worker, int position) => position >= worker ? Steps[worker].Entry : null;
    public LockEntry? Wait(int worker, int position) =>
        position >= worker + rows.Length ? Steps[worker + rows.Length].Entry : null;
    public bool IsVictim(int worker, int position) => position == Outcome && rows[worker].Worker.IsVictim;

    public string Label(int position)
    {
        if (position == Outcome) return "Outcome";
        var step = Steps[position];
        var action = step.Entry.Link.Role == "Waiter" ? "waits" :
            step.Entry.Pending ? "queues" : step.Entry.Exchange ? "owns" : "holds";
        return $"{rows[step.WorkerIndex].Session} {action} {step.Entry.Reference}";
    }

    public (string Title, string Detail) Explain(int position)
    {
        if (position == Outcome)
        {
            var victims = rows.Where(r => r.Worker.IsVictim).Select(r => r.Session).ToArray();
            if (victims.Length == 0) return ("Cycle complete", "No victim is identified among these workers.");
            return ("Victim · " + string.Join(", ", victims),
                "SQL Server rolls back the victim transaction to break the deadlock. The diagram shows the dependencies before rollback.");
        }
        var step = Steps[position];
        var entry = step.Entry;
        string Resource(LockEntry item) => $"{item.Reference} ({item.KeyValue ?? (item.HasPage ? item.Location : item.DisplayName)})";
        if (entry.Link.Role == "Owner" && !entry.Pending && !entry.Exchange)
            return ("Lock held", $"{rows[step.WorkerIndex].Session} holds {entry.Mode} on {Resource(entry)}.");
        if (entry.Link.Role == "Owner")
            return (entry.Pending ? "Queued request" : entry.Exchange ? "Exchange owner" : "Lock held", step.Description);
        var peer = Blocker(step.WorkerIndex);
        var title = position == Outcome - 1 ? "Circular wait complete" :
            $"{rows[step.WorkerIndex].Session} waits for {rows[peer].Session}";
        var owner = Steps[peer].Entry;
        var reason = owner.Exchange ? "owns the exchange" :
            owner.Pending ? $"has a queued {owner.Mode} request" : $"holds {owner.Mode}";
        var action = entry.Exchange ? "waits" : entry.Link.Request.RequestType == "convert"
            ? $"waits to convert to {entry.Mode}" : $"requests {entry.Mode}";
        var detail = $"{rows[step.WorkerIndex].Session} {action} on {Resource(entry)}. {rows[peer].Session} {reason} on that resource.";
        if (position == Outcome - 1 && rows.Length == 2)
            detail += $" {rows[peer].Session} is already waiting on {Steps[rows.Length].Entry.Reference}.";
        return (title, detail);
    }
}
