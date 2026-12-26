using System.Text.RegularExpressions;
using DeadlockAnalyser.Core.Models;

namespace DeadlockAnalyser.Core.Resources.Keys;

public static partial class KeyLock
{
    [GeneratedRegex(@"^\s*KEY:\s*(\d+):(\d+)\s+\(([0-9a-f]{12})\)\s*$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex WaitPattern();

    // A HoBT identifies a partition, not a row. Only use this resource's waiters.
    public static string? Hash(DeadlockGraph graph, ResourceLocator target)
    {
        if (target.Resource.Type != "keylock" || target.DatabaseId == null || target.HobtId == null) return null;
        var ids = target.Resource.Waiters.Select(w => w.ProcessId).ToHashSet();
        string? hash = null;
        foreach (var worker in graph.Processes.Where(p => ids.Contains(p.Id)))
        {
            var match = WaitPattern().Match(worker.Attributes.GetValueOrDefault("waitresource") ?? "");
            if (!match.Success || !int.TryParse(match.Groups[1].Value, out var db) ||
                !long.TryParse(match.Groups[2].Value, out var hobt) ||
                db != target.DatabaseId || hobt != target.HobtId) continue;
            var current = match.Groups[3].Value.ToLowerInvariant();
            if (hash != null && hash != current) return null;
            hash = current;
        }
        return hash;
    }
}
