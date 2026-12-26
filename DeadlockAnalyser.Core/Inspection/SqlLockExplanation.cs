using DeadlockAnalyser.Core.Overview;

namespace DeadlockAnalyser.Core.Inspection;

internal static class SqlLockExplanation
{
    internal static string Purpose(string? operation, string mode)
    {
        if (operation == "SELECT")
            return mode is "S" or "IS" or "RangeS-S"
                ? "The SELECT likely needs shared access to read matching data."
                : "Check the SELECT for locking hints or earlier writes.";
        if (operation is not ("INSERT" or "UPDATE" or "DELETE" or "MERGE")) return "";
        if (mode is "S" or "IS") return $"The {operation} may read source rows or validate a foreign key.";
        return operation switch
        {
            "UPDATE" => "The UPDATE may lock qualifying rows and affected index entries.",
            "INSERT" => "The INSERT may protect new rows and their index entries.",
            "DELETE" => "The DELETE may protect rows and index entries being removed.",
            _ => "The MERGE may lock matching rows and maintain indexes for the selected action."
        };
    }

    internal static string TooltipExplanation(SqlInspection sql, LockEntry entry)
    {
        var reason = Explain(sql, entry);
        var acquisition = sql.Acquisitions.FirstOrDefault(a => a.Entry == entry);
        if (acquisition == null) return reason;
        var statement = sql.Text[acquisition.Start..acquisition.End].Trim();
        return reason + Environment.NewLine + (statement.Length > 360 ? statement[..360] + "…" : statement);
    }

    internal static string Explain(SqlInspection sql, LockEntry e)
    {
        if (e.Exchange)
            return $"Parallel workers coordinate at plan node {e.Resource.Resource.NodeId}. {e.Location}. This is an exchange dependency, not a lock.";
        string reason = LockExplanation.Protection(e.Mode);
        reason += e.Resource.Resource.Type switch
        {
            "keylock" => " This lock covers an index key.",
            "pagelock" => " This lock covers a page, so different rows on that page can conflict.",
            "objectlock" => " This lock applies at object scope. Intent locks signal finer-grained activity.",
            "ridlock" => " This identifies a row in a heap.",
            _ => ""
        };
        if (sql.Acquisitions.FirstOrDefault(a => a.Entry == e) is { } acquisition)
            return $"{acquisition.Summary} {Purpose(acquisition.Operation, e.Mode)} {reason}";
        var hit = sql.Hits.FirstOrDefault(h => h.Entry == e && h.Offset >= sql.Start && h.Offset < sql.End);
        string context = sql.Match == StatementMatch.Partial && hit != null
            ? "Partial SQL match on this resource."
            : !sql.Confirmed || hit == null
            ? "No verified name match in this statement. Check earlier statements, triggers and the execution plan."
            : hit.Tentative ? "A partial SQL fragment suggests a name match. Verify it in the plan."
            : $"The captured {sql.Operation ?? "SQL"} references this resource by name.";
        if (hit != null && sql.Match != StatementMatch.Unverified && !hit.Tentative && e.Pending)
            context += " " + Purpose(sql.Operation, e.Mode);
        if (!e.Pending) context += " The current statement may have inherited this lock from earlier work.";
        if (e.Link.Request.RequestType == "convert") context += " The worker requested a mode change.";
        if (e.Link.Role == "Owner" && e.Pending) context += " The owner list shows a queued request, not proof of a grant.";
        return $"{context} {reason}";
    }
}
