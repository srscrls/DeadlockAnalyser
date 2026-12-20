namespace DeadlockAnalyser.Core;

public record CycleList(IReadOnlyList<CycleStep[]> Paths, bool Truncated)
{
    // Enumerate simple directed cycles. Use the lowest process ordinal as the
    // start so rotations match, but different resource paths stay distinct.
    public static CycleList Build(GraphDetails graph, int limit = 1000)
    {
        var paths = new List<CycleStep[]>();
        var index = new Dictionary<ProcessDetails, int>(ReferenceEqualityComparer.Instance);
        for (int i = 0; i < graph.Processes.Length; i++) index.Add(graph.Processes[i], i);
        var waits = graph.Resources.SelectMany(r => r.Requests
            .Where(w => w.Role == "Waiter" && w.Participant != null)
            .DistinctBy(w => w.Request.ProcessId)
            .Select(w => (Resource: r, Waiter: w))).ToLookup(x => index[x.Waiter.Participant!]);

        IEnumerable<CycleStep> Outgoing(int worker)
        {
            foreach (var (resource, waiter) in waits[worker])
                foreach (var owner in resource.Requests.Where(q => q.Role == "Owner").DistinctBy(q => q.Request.ProcessId))
                    if (owner.Participant != null && owner.Participant != waiter.Participant)
                        yield return new(resource, waiter, owner);
        }

        var usedWorkers = new HashSet<int>();
        var usedResources = new HashSet<ResourceDetails>(ReferenceEqualityComparer.Instance);
        var path = new List<CycleStep>();
        var stack = new Stack<IEnumerator<CycleStep>>();
        int budget = 1_000_000;
        for (int start = 0; start < graph.Processes.Length; start++)
        {
            usedWorkers.Add(start);
            stack.Push(Outgoing(start).GetEnumerator());
            while (stack.TryPeek(out var next))
            {
                if (--budget < 0) return new(paths, true);
                if (!next.MoveNext())
                {
                    stack.Pop().Dispose();
                    if (path.Count == 0) break;
                    var last = path[^1];
                    usedResources.Remove(last.Resource);
                    usedWorkers.Remove(index[last.Owner.Participant!]);
                    path.RemoveAt(path.Count - 1);
                    continue;
                }

                var step = next.Current;
                var target = index[step.Owner.Participant!];
                if (target < start || usedResources.Contains(step.Resource)) continue;
                if (target == start)
                {
                    if (paths.Count == limit) return new(paths, true);
                    paths.Add([.. path, step]);
                }
                else if (usedWorkers.Add(target))
                {
                    usedResources.Add(step.Resource);
                    path.Add(step);
                    stack.Push(Outgoing(target).GetEnumerator());
                }
            }
            usedWorkers.Clear();
        }
        return new(paths, false);
    }
}
