using DeadlockAnalyser.Core.Caching;
using DeadlockAnalyser.Core.Models;
using DeadlockAnalyser.Core.Resources;

namespace DeadlockAnalyser.ViewModels.Overview;

// One session per imported batch. Only the original cache is shared across captures.
public sealed class ResolutionSession
{
    private readonly ResolutionCache original = new();
    private readonly Dictionary<DeadlockGraph, ResolutionCache> restored = new(ReferenceEqualityComparer.Instance);
    public string OriginalServer { get; private set; } = "";
    public ResolutionCache Cache { get; private set; }

    public ResolutionSession() => Cache = original;

    public string Select(DeadlockGraph? source, string server)
    {
        OriginalServer = server;
        Cache = source == null ? original : restored.GetValueOrDefault(source, original);
        return Cache.Mapping?.Server ?? server;
    }

    public void Map(DeadlockGraph source, string currentServer, DatabaseMapping mapping)
    {
        if (Cache.Mapping == null) OriginalServer = currentServer;
        restored[source] = new ResolutionCache { Mapping = mapping };
    }

    public void Unmap(DeadlockGraph source) => restored.Remove(source);
}
