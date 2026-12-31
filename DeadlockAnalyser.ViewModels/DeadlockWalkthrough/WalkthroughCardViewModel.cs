using DeadlockAnalyser.Core.Inspection;
using DeadlockAnalyser.Core.Overview;
using DeadlockAnalyser.ViewModels.Inspection;
using DeadlockAnalyser.ViewModels.Sources;

namespace DeadlockAnalyser.ViewModels.DeadlockWalkthrough;

public sealed class WalkthroughCardViewModel
{
    public LockEntry? Entry { get; }
    public int? FrameIndex { get; }
    private readonly Lazy<LockDetailsViewModel>? explanation;
    public LockDetailsViewModel? Explanation => explanation?.Value;
    public string Title { get; }
    public string Detail { get; } = "";
    public string Mode => Entry?.Mode ?? "";
    public bool Clickable => Entry?.HasPage == true || Entry?.KeyValue != null;
    public string? Tooltip => Entry == null ? null : $"{Title}\n{Detail}\n{Entry.Location}";

    internal WalkthroughCardViewModel(LockEntry? entry, StackInspection stack, ProcessDetails worker, string placeholder)
    {
        Entry = entry;
        if (entry == null)
        {
            Title = placeholder;
            return;
        }
        FrameIndex = stack.Matches.GetValueOrDefault(entry)?.FrameIndex;
        explanation = new(() => new(entry, stack, FrameSources.Name(worker, FrameIndex ?? 0)));
        var role = entry.Link.Role == "Waiter" ? "Requested" : entry.Pending ? "Queued" : entry.Exchange ? "Owner" : "Held";
        var conversion = entry.Link.Request.RequestType == "convert" ? " · Conversion" : "";
        Title = $"{role} · {entry.Reference} {entry.InspectionResource}{conversion}";
        var item = entry.Resource.Resource;
        var detail = entry.Exchange ? entry.Location : entry.DisplayName;
        if (!string.IsNullOrWhiteSpace(item.IndexName)) detail += $" · {item.IndexName}";
        if (stack.Matches.TryGetValue(entry, out var match))
        {
            var source = stack.Sources[match.FrameIndex];
            var acquisition = source.Acquisitions.FirstOrDefault(a => a.Entry == entry);
            var line = source.StatementLine(entry)?.ToString() ?? "?";
            if (acquisition?.AlternativeUpdateLines.Length > 0)
            {
                var updates = string.Join(", ", acquisition.AlternativeUpdateLines.Select(n => $"UPDATE on line {n}"));
                detail = $"Possible INSERT on line {line} or {updates}   \u00b7   {detail}";
            }
            else detail += $"   \u00b7   {(match.Inferred ? "Likely " : "")}{match.Operation} \u00b7 line {line}";
        }
        else if (!entry.Exchange) detail += "   ·   No matching SQL statement";
        if (entry.KeyValue != null) detail += $" · {entry.Candidate?.Note ?? item.Id}";
        Detail = detail;
    }
}
