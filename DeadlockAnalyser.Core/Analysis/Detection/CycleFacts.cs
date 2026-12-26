using DeadlockAnalyser.Core.Sql;
using DeadlockAnalyser.Core.Cycles;
using DeadlockAnalyser.Core.Models;
using DeadlockAnalyser.Core.Overview;

namespace DeadlockAnalyser.Core.Analysis;

internal sealed class CycleFacts
{
    public CycleStep[] Path { get; }
    public ResourceDetails[] Resources { get; }
    public CycleStep? Exchange { get; }
    public CycleStep? Conversion { get; }
    public CycleStep? Page { get; }
    public CycleStep? Read { get; }
    public CycleStep? Access { get; }
    public bool Queued { get; }
    public bool SameTable { get; }
    public bool TwoKeys { get; }

    internal static IEnumerable<LockRequest> Owners(CycleStep s) =>
        s.Resource.Resource.Owners.Where(o => o.ProcessId == s.Owner.Request.ProcessId);

    public CycleFacts(CycleStep[] path)
    {
        ArgumentOutOfRangeException.ThrowIfZero(path.Length);
        Path = path;
        Resources = path.Select(s => s.Resource).DistinctBy(r => r.Number).ToArray();
        Exchange = path.FirstOrDefault(s => s.Resource.Resource.IsExchange);
        Queued = path.Any(s => s.Owner.Request.RequestType is "wait" or "convert");
        Conversion = path.FirstOrDefault(s => s.Waiter.Request.RequestType == "convert");
        Page = path.FirstOrDefault(s => s.Resource.Resource.Type == "pagelock");
        Read = path.FirstOrDefault(s => s.Waiter.Request.Mode == "S" && s.Owner.Request.Mode == "X");
        Access = path.FirstOrDefault(s => s.Owner.Request.Mode is "S" or "RangeS-S" &&
            s.Waiter.Request.Mode is "X" or "U" && s.Resource.Resource.Type == "keylock");
        SameTable = Resources[0].Resource.ObjectName is { Length: > 0 } name &&
            Resources.All(r => SqlObjectNameMatcher.SameObject(r.Resource.ObjectName, name));
        TwoKeys = path.Length == 2 && Resources.Length == 2 && SameTable &&
            Resources.All(r => r.KeyHash != null) && Resources[0].KeyHash != Resources[1].KeyHash &&
            Resources[0].Resource.IndexName != null && Resources[0].Resource.IndexName == Resources[1].Resource.IndexName;
    }
}
