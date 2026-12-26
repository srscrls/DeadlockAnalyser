using DeadlockAnalyser.Core.Models;
using DeadlockAnalyser.Core.Overview;

namespace DeadlockAnalyser.Core.Cycles;

public static class DependencyCycles
{
    // Use request identity: two resources can have identical owner and waiter records.
    public static IReadOnlySet<RequestDetails> Find(GraphDetails graph)
    {
        var result = new HashSet<RequestDetails>(ReferenceEqualityComparer.Instance);
        var groups = graph.Resources.Select(r => new
        {
            Owners = r.Requests.Where(q => q.Role == "Owner" && q.Participant != null).ToArray(),
            Waiters = r.Requests.Where(q => q.Role == "Waiter" && q.Participant != null).ToArray()
        }).ToArray();
        var owned = groups.SelectMany(g => g.Owners.Select(o => (o.Request.ProcessId, Group: g)))
            .ToLookup(x => x.ProcessId, x => x.Group);
        var waits = groups.SelectMany(g => g.Waiters.Select(w => (Waiter: w, g.Owners)));

        foreach (var worker in waits.GroupBy(x => x.Waiter.Request.ProcessId))
        {
            // Walk backwards once per waiter to find all workers with a path to it.
            var reached = new HashSet<string> { worker.Key };
            var queue = new Queue<string>();
            queue.Enqueue(worker.Key);
            while (queue.TryDequeue(out var id))
                foreach (var group in owned[id])
                    foreach (var waiter in group.Waiters)
                        if (reached.Add(waiter.Request.ProcessId))
                            queue.Enqueue(waiter.Request.ProcessId);

            foreach (var (waiter, owners) in worker)
            foreach (var owner in owners)
            {
                // A conversion can list the same worker on both sides of a lock.
                var id = owner.Request.ProcessId;
                if (id == worker.Key || !reached.Contains(id)) continue;
                result.Add(waiter);
                result.Add(owner);
            }
        }
        return result;
    }
}
