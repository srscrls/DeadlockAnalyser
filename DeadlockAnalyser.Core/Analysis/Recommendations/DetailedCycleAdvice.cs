using DeadlockAnalyser.Core.Cycles;

namespace DeadlockAnalyser.Core.Analysis;

// The text report considers every matching owner entry and can describe multiple causes.
internal static class DetailedCycleAdvice
{
    public static (List<string> Flags, List<string> Reasons, List<string> Advice) Build(CycleStep[] path)
    {
        var locks = path.Where(s => s.Resource.Resource.Type.EndsWith("lock", StringComparison.OrdinalIgnoreCase)).ToArray();
        var exchanges = path.Where(s => s.Resource.Resource.IsExchange).ToArray();
        var reasons = new List<string>();
        var advice = new List<string>();
        var flags = new List<string>();
        if (locks.Length > 0) flags.Add("Lock");
        if (exchanges.Length > 0) flags.Add("parallel exchange");
        if (locks.Length + exchanges.Length < path.Length) flags.Add("other resource");

        if (locks.Length > 0)
        {
            var objects = locks.Select(s => s.Resource.Resource.ObjectName).OfType<string>().Distinct().ToArray();
            if (objects.Length > 1)
            {
                reasons.Add("The wait chain crosses multiple objects. Different access orders could explain the circular wait.");
                advice.Add($"Compare the transaction paths touching {string.Join(", ", objects)}. Check earlier statements and triggers for reversed access order, then test a consistent order.");
            }
            else if (objects.Length == 1 && locks.Length > 1)
            {
                reasons.Add($"Multiple lock requests in the cycle reference {objects[0]}. Check whether the plans visit keys, pages or indexes in different orders.");
                advice.Add("Compare the access paths and update order on that object. Test processing overlapping key ranges in a consistent order.");
            }
            if (locks.Any(s => s.Waiter.Request.RequestType == "convert"))
            {
                flags.Add("conversion");
                reasons.Add("A worker is trying to change an existing lock mode while the wait chain leads back to it.");
                advice.Add("Inspect the conversion steps for separate read and update statements. Where semantics allow, test one conditional update and compare the resulting locks.");
            }
            if (locks.Any(s => CycleFacts.Owners(s).Any(q => q.RequestType is "wait" or "convert")))
            {
                reasons.Add("An owner entry is itself marked wait or convert. Queue order may contribute. That entry alone does not prove a granted lock.");
                advice.Add("Inspect the full owner and waiter lists for queued requests before attributing blocking to a particular lock mode.");
            }
            if (locks.Any(s => s.Resource.Resource.Type == "pagelock"))
                advice.Add("For the pages listed below, compare actual rows read with rows returned. If scans touch unrelated rows, test a narrower access path and measure reads and lock duration.");
            if (locks.Any(s => s.Waiter.Request.Mode == "S" && CycleFacts.Owners(s).Any(q => q.Mode == "X" && q.RequestType == null)))
            {
                reasons.Add("A shared read request encounters an exclusive owner on the same resource.");
                advice.Add("Check how long the writer keeps its transaction open. Move unrelated work outside it and compare read waits under concurrent load.");
            }
            if (advice.Count == 0)
                advice.Add("Review the transactions holding these locks for earlier writes and long gaps before commit. Reproduce the overlap with the same parameters.");
        }
        if (exchanges.Length > 0)
        {
            var nodes = exchanges.Select(s => s.Resource.Resource.NodeId ?? "?").Distinct();
            reasons.Add((locks.Length > 0 ? "The lock chain also runs through parallel workers." : "Parallel workers form part of the wait chain.") +
                " An exchange wait alone does not establish that parallelism caused the deadlock.");
            advice.Add($"Match exchange node IDs {string.Join(", ", nodes)} to the corresponding plans. Compare per-worker row counts and upstream waits. Test a lower query-level degree of parallelism against the original plan under load.");
        }
        if (locks.Length + exchanges.Length < path.Length)
        {
            reasons.Add("The cycle includes a resource outside the supported lock and exchange rules.");
            advice.Add("Inspect the resource attributes and matching execution plans before choosing a mitigation.");
        }

        return (flags, reasons, advice);
    }
}
