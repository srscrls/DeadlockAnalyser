namespace DeadlockAnalyser.Core;

public static class LockExplanation
{
    // SQL Server common lock compatibility matrix. Unknown pairs supply no blocking evidence.
    private static bool Conflicts(string requested, string? held) => requested switch
    {
        "IS" => held == "X",
        "S" => held is "IX" or "SIX" or "X",
        "U" => held is "U" or "IX" or "SIX" or "X",
        "IX" => held is "S" or "U" or "SIX" or "X",
        "SIX" => held is "S" or "U" or "IX" or "SIX" or "X",
        "X" => held is "IS" or "S" or "U" or "IX" or "SIX" or "X",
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

    private static string Identity(RequestDetails peer) =>
        peer.Participant == null ? peer.Request.ProcessId : LockRow.Identity(peer.Participant);

    public static string Blocking(LockEntry entry) =>
        string.Join(Environment.NewLine, Peers(entry).DistinctBy(p => p.Request.ProcessId).Select(peer =>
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
