using DeadlockAnalyser.Core.Sql;
using DeadlockAnalyser.Core.Inspection;
using DeadlockAnalyser.Core.Overview;
using DeadlockAnalyser.ViewModels.Sources;

namespace DeadlockAnalyser.ViewModels.Inspection;

public sealed class LockReasonViewModel
{
    public LockEntry Entry { get; }
    public string Title => Entry.InspectionTitle;
    public string Summary { get; }
    private readonly Lazy<LockDetailsViewModel> details;
    public LockDetailsViewModel Details => details.Value;

    internal LockReasonViewModel(LockEntry entry, LockEntry[] locks, StackInspection stack, ProcessDetails worker)
    {
        Entry = entry;
        stack.Matches.TryGetValue(entry, out var match);
        details = new(() => new(entry, stack, match == null ? "" : FrameSources.Name(worker, match.FrameIndex)));
        if (entry.Exchange)
        {
            Summary = "Parallel exchange";
            return;
        }
        if (match == null) Summary = "No matching SQL statement";
        else
        {
            var line = stack.Sources[match.FrameIndex].StatementLine(entry)?.ToString() ?? "?";
            Summary = $"{match.Operation} · Frame {match.FrameIndex + 1}, line {line}{(match.Inferred ? " · Likely" : "")}";
        }
        if (entry.Resource.Resource is { Type: "keylock", IndexName: { } index, ObjectName: { } name } &&
            locks.Any(other => SqlObjectNameMatcher.SameObject(other.Resource.Resource.ObjectName, name) &&
                other.Resource.Resource.IndexName is { } otherIndex && otherIndex != index))
            Summary += $"\n{entry.Resource.Table} · {index}";
    }
}
