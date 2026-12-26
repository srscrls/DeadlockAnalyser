using DeadlockAnalyser.Core.Cycles;
using DeadlockAnalyser.Core.Overview;

namespace DeadlockAnalyser.Core.Analysis;

internal sealed class RecommendationBuilder
{
    private readonly List<AnalysisAdvice> advice = [];

    private void Add(string title, string reason, string check, string? code = null, string? label = null) =>
        advice.Add(new($"{advice.Count + 1:00}    {title}", reason, check, code, label, advice.Count == 0));

    public static AnalysisAdvice[] Build(DeadlockPattern pattern, CycleFacts facts, string? sql)
    {
        var builder = new RecommendationBuilder();
        switch (pattern)
        {
            case DeadlockPattern.MixedExchange:
            case DeadlockPattern.ParallelExchange:
                builder.Exchange(facts.Exchange!, pattern == DeadlockPattern.MixedExchange);
                break;
            case DeadlockPattern.QueuedLock:
            case DeadlockPattern.Conversion:
            case DeadlockPattern.PageConversion:
                builder.Conversion(facts.Page, facts.Conversion);
                break;
            case DeadlockPattern.BookmarkLookup:
            case DeadlockPattern.HeapLookup:
                builder.Lookup(facts.Read!.Waiter.Participant!, facts.Access!.Resource.Resource.IndexName!, sql);
                break;
            case DeadlockPattern.PageLock:
                builder.Page();
                break;
            case DeadlockPattern.KeyRange:
                builder.Range();
                break;
            case DeadlockPattern.OppositeKeys:
            case DeadlockPattern.OppositeResources:
                builder.AccessOrder(facts);
                break;
            case DeadlockPattern.CircularWait:
                builder.TraceChain();
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(pattern));
        }
        builder.Supplementary(facts);
        return [.. builder.advice];
    }

    private void Exchange(CycleStep exchange, bool mixed)
    {
        Add("Inspect the parallel execution plan", $"Locate the exchange in the matching plan for {exchange.Waiter.Participant!.DisplayProcedure}. Compare actual rows per worker and rows read versus returned.",
            "A serial test can remove the exchange but leave lock waits. Compare CPU, elapsed time and blocking. Merge with any existing OPTION clause.",
            SqlSuggestions.SerialPlan, "Controlled test only · statement hint");
        if (mixed) Add("Review lock duration", "Trace the transactions blocking the parallel workers before changing parallelism.",
            "Check for remaining waits under the original concurrent workload.");
    }

    private void Conversion(CycleStep? page, CycleStep? conversion)
    {
        if (page != null)
            Add("Check the page access path", $"Inspect the read and write plans for {page.Resource.Table ?? page.Resource.Label}. Separate rows on one page can conflict. Compare rows read with rows returned.",
                "If a broad scan is confirmed, test a more selective index and compare logical reads.");
        Add("Trace the original lock requests", "Compare the granted modes with the requested modes and inspect statements earlier in each transaction.",
            "A queued request is not proof of a grant. Check the wait queue before changing isolation.");
        if (conversion?.Waiter.Request.Mode == "X" && conversion.Resource.Requests.Any(q => q.Role == "Owner" &&
            q.Request.ProcessId == conversion.Waiter.Request.ProcessId && q.Request.Mode == "S" && q.Request.RequestType == null))
            Add("Review read then update logic", "If the read always precedes an update, test an atomic conditional update or reserve the row on the initial read.",
                "Update locks can increase blocking. Test with concurrent writers.", SqlSuggestions.UpdateLock, "Initial read · test only");
    }

    private void Lookup(ProcessDetails reader, string index, string? sql)
    {
        bool script = sql?.StartsWith("CREATE", StringComparison.Ordinal) == true;
        Add("Test a covering index", $"Compare the SELECT list and predicates with {index}. " +
            (sql == null ? "Check for missing columns before extending this index." : script ? "Use a test copy without the existing index. Preserve its deployment options when adapting the definition." : "Test this INCLUDE list in the existing index definition, preserving its keys, filter and options."),
            "Check for lookup removal and measure the extra write cost.", sql, script ? "Suggested SQL · test copy only" : "Suggested SQL · index clause only");
        foreach (var hint in new[] { "REPEATABLEREAD", "HOLDLOCK" })
            if (reader.Preview.Contains(hint, StringComparison.OrdinalIgnoreCase))
                Add($"Review {hint}", "This hint can retain shared locks through the transaction. Check whether that guarantee is required.",
                    "Test concurrent changes and repeat reads before relaxing isolation.");
    }

    private void Page() =>
        Add("Check page access and index selectivity", "Compare actual rows read with rows returned. If a scan touches unrelated rows, test an index aligned with the filter.",
            "A page lock alone does not prove a scan. Compare logical reads and lock duration.");

    private void Range() =>
        Add("Review range protection", "Check SERIALIZABLE and HOLDLOCK use and whether the predicate can seek a narrower range.",
            "Preserve any required protection against phantom rows.");

    private void AccessOrder(CycleFacts facts)
    {
        var resources = facts.Resources;
        var workers = facts.Path.Select(s => LockRow.Identity(s.Waiter.Participant!));
        Add("Align the order of resource access", "Compare the two plans and transaction paths. Where possible, acquire overlapping resources in a consistent order.",
            "An ORDER BY on results cannot guarantee lock order. Retest under concurrency.",
            string.Join("\n", workers.Select(worker => $"{worker}    R{resources[0].Number} → R{resources[1].Number}")), "Illustrative sequence · not SQL");
    }

    private void TraceChain() =>
        Add("Trace the blocking chain", "Inspect the owner and waiter for each resource, including earlier statements and nested calls.",
            "Confirm the dependency that can be removed before modifying a statement.");

    private void Supplementary(CycleFacts facts)
    {
        if (facts.Queued || facts.Exchange != null) return;
        if (facts.Conversion is { } conversion && facts.TwoKeys)
            Add("Inspect the lock conversion", $"Check the original mode on R{conversion.Resource.Number} before the request for {conversion.Waiter.Request.Mode}. Trace earlier reads and updates.",
                "Do not assume a shared lock was held before the conversion.");
        if (facts.Read is { } read)
            Add("Review the writer’s transaction", $"Check how long {LockRow.Identity(read.Owner.Participant!)} keeps its X lock. Move unrelated work outside the transaction where safe.",
                "Preserve atomicity and compare blocking under concurrent reads.");
    }
}
