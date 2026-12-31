using DeadlockAnalyser.Core.Inspection;
using DeadlockAnalyser.Core.Overview;

namespace DeadlockAnalyser.ViewModels.Inspection;

public sealed class LockDetailsViewModel
{
    public LockConflict[] Conflicts { get; }
    public string Heading { get; }
    public string Reason { get; }
    public string ModesTitle { get; }
    public KeyValuePair<string, string>[] Modes { get; }
    public string? Path { get; }
    public string? Sql { get; }
    public IReadOnlyList<KeyValuePair<string, string>> Fields { get; }

    internal LockDetailsViewModel(LockEntry entry, StackInspection stack, string frameName)
    {
        var resource = entry.Resource;
        var item = resource.Resource;
        stack.Matches.TryGetValue(entry, out var match);
        Heading = entry.Exchange ? "Why this exchange?" : "Why this lock?";
        Reason = LockExplanation.Reason(entry, match);
        if (match != null && stack.Sources[match.FrameIndex].Acquisitions
            .FirstOrDefault(a => a.Entry == entry && a.ActiveInsert) is { } insert)
            Reason = insert.Summary + " " + Reason;
        if (stack.TransactionReason(entry) is { } context) Reason = context + " " + Reason;
        ModesTitle = $"Typical modes · {match?.Operation}";
        Modes = match?.TypicalModes.Select(m => KeyValuePair.Create(m.Mode, m.Purpose)).ToArray() ?? [];
        Path = match == null ? null : stack.SqlPath(entry, frameName);
        Sql = match?.Sql;
        Conflicts = LockExplanation.BlockersAndWaiters(entry).Select(peer =>
        {
            var held = entry.Pending ? peer : entry.Link;
            var requested = entry.Pending ? entry.Link : peer;
            var owner = LockExplanation.Identity(held);
            var waiter = LockExplanation.Identity(requested);
            return new LockConflict(entry.Pending,
                entry.Pending ? $"{waiter} is blocked by {owner}" : $"{owner} blocks {waiter}",
                $"{owner} holds", LockExplanation.ModeLabel(held.Request.Mode),
                $"{waiter} requests", LockExplanation.ModeLabel(requested.Request.Mode));
        }).ToArray();

        var fields = new List<KeyValuePair<string, string>>();
        void Field(string label, string? value)
        {
            if (!string.IsNullOrWhiteSpace(value)) fields.Add(new(label, value));
        }
        if (entry.Exchange)
        {
            Field("Node", item.NodeId);
            Field("Wait type", item.WaitType);
            Field("Activity", entry.Link.Activity);
        }
        else
        {
            Field("Table", resource.Table == null ? item.ObjectName :
                string.Join(".", new[] { resource.Schema, resource.Table }.OfType<string>()));
            Field("Index", item.IndexName);
            if (resource.Rid != null) Field("RID", resource.Rid);
            else if (entry.HasPage) Field("Page", $"{item.Attributes["fileid"]}:{item.Attributes["pageid"]}");
            if (entry.KeyValue != null) Field("Current key", entry.KeyValue);
            else Field("Key hash", resource.KeyHash);
            if (int.TryParse(entry.Link.Participant?.Process.Attributes.GetValueOrDefault("trancount"), out int count) && count > 0)
                Field("Transaction", $"Open at capture (count {count})");
            if (match != null) Field("Scope", stack.Sources[match.FrameIndex].InheritedTransaction);
        }
        Field(entry.Exchange ? "Resource ID" : "Lock ID", item.Id);
        Fields = fields;
    }
}
