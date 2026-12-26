using System.Text.RegularExpressions;
using DeadlockAnalyser.Core.Models;

namespace DeadlockAnalyser.Core.Resources.Keys;

public static partial class HeapRid
{
    [GeneratedRegex(@"^\s*RID:\s*([0-9]+):([0-9]+):([0-9]+):([0-9]+)\s*$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex WaitPattern();

    // The resource node identifies the page. Its waiter supplies the slot.
    public static string? Address(DeadlockGraph graph, ResourceLocator target)
    {
        if (target.Resource.Type != "ridlock" || target.HobtId == null ||
            target.DatabaseId is not > 0 || target.FileId is not > 0 || target.PageId is not > 0) return null;
        ushort? slot = null;
        foreach (var waiter in target.Resource.Waiters)
        {
            var workers = graph.Processes.Where(p => p.Id == waiter.ProcessId).ToArray();
            if (workers.Length != 1) return null;
            var match = WaitPattern().Match(workers[0].Attributes.GetValueOrDefault("waitresource") ?? "");
            if (!match.Success || !int.TryParse(match.Groups[1].Value, out var db) || db != target.DatabaseId ||
                !int.TryParse(match.Groups[2].Value, out var file) || file != target.FileId ||
                !int.TryParse(match.Groups[3].Value, out var page) || page != target.PageId ||
                !ushort.TryParse(match.Groups[4].Value, out var current) ||
                slot.HasValue && slot != current) return null;
            slot = current;
        }
        return slot == null ? null : $"{target.FileId}:{target.PageId}:{slot}";
    }
}
