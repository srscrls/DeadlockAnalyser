using DeadlockAnalyser.Core.Inspection;
using DeadlockAnalyser.Core.Overview;

namespace DeadlockAnalyser.ViewModels.DeadlockWalkthrough;

public sealed class WalkthroughCardViewModel
{
    public LockEntry? Entry { get; }
    public string Title { get; }
    public string Detail { get; } = "";
    public string Mode => Entry?.Mode ?? "";
    public bool Clickable => Entry?.HasPage == true || Entry?.KeyValue != null;
    public string? Tooltip => Entry == null ? null : $"{Title}\n{Detail}\n{Entry.Location}";

    internal WalkthroughCardViewModel(LockEntry? entry, StackInspection stack, string placeholder)
    {
        Entry = entry;
        if (entry == null)
        {
            Title = placeholder;
            return;
        }
        var role = entry.Link.Role == "Waiter" ? "Requested" : entry.Pending ? "Queued" : entry.Exchange ? "Owner" : "Held";
        var title = $"{role}   ·   {entry.Reference}   ·   {entry.Location}";
        var detail = entry.DisplayName;
        if (entry.KeyValue != null)
        {
            title = $"{role}   ·   {entry.Reference}   ·   {entry.KeyValue}   ·   {entry.Resource.Resource.IndexName}";
            detail = entry.Candidate?.Note is { } note
                ? $"{entry.Resource.Table ?? entry.DisplayName}   ·   {note}"
                : $"{entry.DisplayName}   ·   {entry.Resource.Resource.Id}";
        }
        if (stack.Matches.TryGetValue(entry, out var match))
        {
            var source = stack.Sources[match.FrameIndex];
            var line = source.StatementLine(entry)?.ToString() ?? "?";
            detail += $"   ·   {(match.Inferred ? "Likely " : "")}{match.Operation} · line {line}";
        }
        else if (!entry.Exchange) detail += "   ·   No matching SQL statement";
        Title = title;
        Detail = detail;
    }
}
