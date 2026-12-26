using DeadlockAnalyser.Core.Models;
using DeadlockAnalyser.Core.Resources.Keys;
using DeadlockAnalyser.Core.Resources;

namespace DeadlockAnalyser.Core.Overview;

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
        Resources = graph.Resources.Select((resource, index) =>
        {
            RequestDetails Link(LockRequest request, bool owner) =>
                new(request, owner ? "Owner" : "Waiter", byId[request.ProcessId].FirstOrDefault(),
                    resource.Attributes.GetValueOrDefault(owner ? "ownerActivity" : "waiterActivity"));

            var target = ResourceLocator.From(graph, resource);
            return new ResourceDetails(resource, resource.Owners.Select(o => Link(o, true))
                .Concat(resource.Waiters.Select(w => Link(w, false))).ToArray())
            {
                Number = index + 1,
                Rid = HeapRid.Address(graph, target),
                KeyHash = resource.Type == "keylock" ? KeyLock.Hash(graph, target) : null,
                Table = resource.IsExchange ? null : target.Table,
                Schema = resource.IsExchange ? null : target.Schema,
                Database = resource.IsExchange ? null : target.Database
            };
        }).ToArray();
    }
}
