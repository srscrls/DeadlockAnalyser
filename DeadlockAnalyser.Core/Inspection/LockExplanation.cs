using DeadlockAnalyser.Core.Models;
using DeadlockAnalyser.Core.Overview;

namespace DeadlockAnalyser.Core.Inspection;

public static class LockExplanation
{
    // SQL Server common lock compatibility matrix. Unknown pairs supply no blocking evidence.
    private static bool Conflicts(string requested, string? held) => requested switch
    {
        "RangeS-S" => held == "X",
        "IS" => held == "X",
        "S" => held is "IX" or "SIX" or "X",
        "U" => held is "U" or "IX" or "SIX" or "X",
        "IX" => held is "S" or "U" or "SIX" or "X",
        "SIX" => held is "S" or "U" or "IX" or "SIX" or "X",
        "X" => held is "RangeS-S" or "IS" or "S" or "U" or "IX" or "SIX" or "X",
        _ => false
    };

    private static IEnumerable<RequestDetails> Peers(LockEntry entry)
    {
        if (entry.Exchange || entry.Pending && entry.Link.Role == "Owner") yield break;
        foreach (var peer in entry.Resource.Requests)
        {
            if (peer.Request.ProcessId == entry.Link.Request.ProcessId ||
                entry.Active != null && !entry.Active.Contains(peer)) continue;
            if (entry.Pending)
            {
                if (peer.Role == "Owner" && peer.Request.RequestType is not ("wait" or "convert")
                    && Conflicts(entry.Mode, peer.Request.Mode)) yield return peer;
            }
            else if (peer.Role == "Waiter" && Conflicts(peer.Request.Mode ?? "", entry.Mode))
                yield return peer;
        }
    }

    public static string Identity(RequestDetails peer) =>
        peer.Participant == null ? peer.Request.ProcessId : LockRow.Identity(peer.Participant);

    public static IEnumerable<RequestDetails> BlockersAndWaiters(LockEntry entry) =>
        Peers(entry).DistinctBy(p => p.Request.ProcessId);

    public static string ModeLabel(string? mode) => mode switch
    {
        "X" => "X · Exclusive",
        "RangeS-S" => "RangeS-S · Shared range",
        "S" => "S · Shared",
        "U" => "U · Update",
        "IX" => "IX · Intent exclusive",
        "IS" => "IS · Intent shared",
        "IU" => "IU · Intent update",
        "SIX" => "SIX · Shared with intent exclusive",
        _ => mode ?? "Unknown"
    };

    public static string Reason(LockEntry entry, StatementLock? match)
    {
        if (entry.Exchange) return "Parallel workers coordinate at an exchange in the execution plan.";
        if (entry.Link.Role == "Owner" && entry.Pending)
            return "This request is queued. SQL Server lists it among the owners but has not confirmed a grant.";
        var action = entry.Link.Request.RequestType == "convert" ? "The worker is requesting a mode change. " : "";
        string purpose = match == null ? "" : SqlLockExplanation.Purpose(match.Operation, entry.Mode);
        var scope = entry.Resource.Resource.Type == "ridlock" ? " The RID identifies a single heap row." :
            entry.HasPage ? " Different rows on this page can conflict." : "";
        return action + (purpose.Length == 0 ? "" : purpose + " ") + Protection(entry.Mode) + scope;
    }

    internal static string Protection(string mode) => mode switch
    {
        "RangeS-S" => "The range lock protects the key and its surrounding range from conflicting writes.",
        "S" => "A shared lock protects the read from conflicting writes.",
        "X" => "Exclusive locks protect uncommitted changes until commit or rollback.",
        "U" => "An update lock reserves a candidate for modification.",
        "IX" => "Intent exclusive signals writes to keys or rows within this resource.",
        "IS" => "Intent shared signals reads protected by locks at a lower level.",
        "IU" => "Intent update signals update locks at a lower level.",
        "SIX" => "Shared with intent exclusive protects a read and allows finer-grained updates.",
        "Sch-S" => "Schema stability protects the object definition during compilation or execution.",
        "Sch-M" => "Schema modification requires exclusive access to change the object definition.",
        _ => $"The report records mode {mode} without a verified purpose."
    };

    public static string Blocking(LockEntry entry) =>
        string.Join(Environment.NewLine, BlockersAndWaiters(entry).Select(peer =>
            entry.Pending
                ? $"Blocked by {Identity(peer)}. Its {peer.Request.Mode} lock conflicts with this {entry.Mode} request."
                : $"Blocks {Identity(peer)} from obtaining {peer.Request.Mode} on this resource."));

    public static string Evidence(LockEntry entry)
    {
        if (entry.Exchange) return entry.Location;
        var lines = new List<string> { entry.Location };
        if (!string.IsNullOrWhiteSpace(entry.KeyValue)) lines.Add($"Current key lookup · {entry.KeyValue}");
        var blocking = Blocking(entry);
        if (blocking.Length > 0) lines.Add(blocking);
        if (!entry.Pending && entry.Mode == "X" &&
            int.TryParse(entry.Link.Participant?.Process.Attributes.GetValueOrDefault("trancount"), out int count) && count > 0)
            lines.Add($"Transaction open at capture (count {count}). An X lock can protect uncommitted changes until commit or rollback.");
        return string.Join(Environment.NewLine, lines);
    }

    public static string Advice(LockRow row)
    {
        foreach (var wait in row.Requested)
        foreach (var owner in Peers(wait))
        foreach (var held in row.Held)
        {
            if (!Peers(held).Any(p => p.Request.ProcessId == owner.Request.ProcessId)) continue;
            var cycle = $"{row.Session} waits for {Identity(owner)} on {wait.Reference}. " +
                $"{Identity(owner)} waits for {row.Session} on {held.Reference}.";
            if (wait.Number == held.Number)
                return cycle + " Review lock upgrades and whether both transactions can request the required mode earlier.";
            return cycle + " Access both resources in the same order in each transaction. Move avoidable delays outside the transaction.";
        }
        return "Check the execution plan and earlier statements. The graph records locks at capture time, not their acquisition history.";
    }
}
