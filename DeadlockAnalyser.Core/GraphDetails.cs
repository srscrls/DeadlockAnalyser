namespace DeadlockAnalyser.Core;

public sealed class GraphDetails
{
    public ProcessDetails[] Processes { get; }
    public ResourceDetails[] Resources { get; }

    public GraphDetails(DeadlockGraph graph)
    {
        var victims = graph.Victims.ToHashSet();
        Processes = graph.Processes.Select(p => new ProcessDetails(p, victims.Contains(p.Id))).ToArray();
        // Parallel execution contexts share a SPID. Graph process IDs distinguish them.
        var byId = Processes.ToLookup(p => p.Process.Id);
        Resources = graph.Resources.Select(resource =>
        {
            RequestDetails Link(LockRequest request, bool owner) =>
                new(request, owner ? "Owner" : "Waiter", byId[request.ProcessId].FirstOrDefault(),
                    resource.Attributes.GetValueOrDefault(owner ? "ownerActivity" : "waiterActivity"));

            return new ResourceDetails(resource, resource.Owners.Select(o => Link(o, true))
                .Concat(resource.Waiters.Select(w => Link(w, false))).ToArray());
        }).ToArray();
    }
}
