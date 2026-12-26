using DeadlockAnalyser.Core.Cycles;
using DeadlockAnalyser.Core.Models;
using DeadlockAnalyser.Core.Overview;
using DeadlockAnalyser.Core.Resources.Keys;

namespace DeadlockAnalyser.Core.Analysis;

public sealed record PatternReport(string Title, string Confidence, string Summary, string Victim,
    string EvidenceTitle, string Evidence, AnalysisWorker[] Workers, AnalysisAdvice[] Advice)
{
    public static PatternReport Build(CycleStep[] path, IReadOnlyDictionary<int, KeyCandidate> keys)
    {
        ArgumentOutOfRangeException.ThrowIfZero(path.Length);
        var rows = new List<AnalysisWorker>();
        var advice = new List<AnalysisAdvice>();
        void Add(string title, string reason, string check, string? code = null, string? label = null) =>
            advice.Add(new($"{advice.Count + 1:00}    {title}", reason, check, code, label, advice.Count == 0));

        string Describe(CycleStep edge, bool owner)
        {
            var item = edge.Resource;
            var r = item.Resource;
            var request = (owner ? edge.Owner : edge.Waiter).Request;
            if (r.IsExchange) return $"Exchange · node {r.NodeId ?? "?"}";
            var value = keys.GetValueOrDefault(item.Number)?.Value;
            var address = value ?? item.Rid ?? item.KeyHash ?? (item.HasPage ? item.Label :
                item.Table ?? r.IndexName ?? r.Type);
            var state = request.RequestType switch { "convert" => "Conversion · ", "wait" when owner => "Queued · ", _ => "" };
            return $"{state}{request.Mode ?? "?"} · R{item.Number} · {address}";
        }

        for (int i = 0; i < path.Length; i++)
        {
            var wait = path[i];
            var worker = wait.Waiter.Participant!;
            rows.Add(new(LockRow.Identity(worker), worker.DisplayProcedure.Split('.').Last(),
                Describe(path[(i + path.Length - 1) % path.Length], true), Describe(wait, false)));
        }

        var victims = path.Select(s => s.Waiter.Participant!).Where(p => p.IsVictim).Select(LockRow.Identity);
        var victim = string.Join(", ", victims);
        string title, summary, confidence = "Captured cycle";
        var resources = path.Select(s => s.Resource).DistinctBy(r => r.Number).ToArray();
        var evidenceTitle = string.Join(" · ", resources.Select(r => r.Resource.IndexName ?? r.Table ?? r.Resource.Type).Distinct());
        var evidence = string.Join("  •  ", resources.Select(r => $"R{r.Number} {r.Table ?? r.Target ?? r.Resource.Type}").Distinct());
        var exchange = path.FirstOrDefault(s => s.Resource.Resource.IsExchange);
        var queued = path.Any(s => s.Owner.Request.RequestType is "wait" or "convert");
        var conversion = path.FirstOrDefault(s => s.Waiter.Request.RequestType == "convert");
        var page = path.FirstOrDefault(s => s.Resource.Resource.Type == "pagelock");
        var read = path.FirstOrDefault(s => s.Waiter.Request.Mode == "S" && s.Owner.Request.Mode == "X");
        var access = path.FirstOrDefault(s => s.Owner.Request.Mode is "S" or "RangeS-S" &&
            s.Waiter.Request.Mode is "X" or "U" && s.Resource.Resource.Type == "keylock");
        bool sameTable = resources[0].Resource.ObjectName is { Length: > 0 } name &&
            resources.All(r => r.Resource.ObjectName == name);
        bool twoKeys = path.Length == 2 && resources.Length == 2 && sameTable &&
            resources.All(r => r.KeyHash != null) && resources[0].KeyHash != resources[1].KeyHash &&
            resources[0].Resource.IndexName != null && resources[0].Resource.IndexName == resources[1].Resource.IndexName;
        bool lookup = path.Length == 2 && sameTable && read != null && access != null &&
            read.Waiter.Participant == access.Owner.Participant && access.Resource.Resource.IndexName != null &&
            (read.Resource.Resource.Type == "ridlock" || read.Resource.Resource.Type == "keylock" &&
            read.Resource.Resource.IndexName != null && read.Resource.Resource.IndexName != access.Resource.Resource.IndexName) &&
            read.Waiter.Participant!.Preview.StartsWith("SELECT", StringComparison.OrdinalIgnoreCase);

        if (exchange != null)
        {
            bool mixed = path.Any(s => !s.Resource.Resource.IsExchange);
            var r = exchange.Resource.Resource;
            title = mixed ? "Parallel exchange and lock waits" : "Parallel exchange deadlock";
            summary = $"{LockRow.Identity(exchange.Waiter.Participant!)} waits at exchange node {r.NodeId ?? "?"}. " +
                (mixed ? "The selected worker chain also contains blocked lock requests." : "The cycle runs through parallel workers.");
            evidenceTitle = r.WaitType ?? "Exchange";
            var ids = exchange.Resource.Requests.Where(q => q.Role == "Owner").Select(q => q.Participant?.Process.Ecid ?? "?");
            evidence = $"{string.Join(", ", resources.Select(x => x.Resource.IndexName).OfType<string>().Distinct())} · Node {r.NodeId ?? "?"} · Owner ECIDs {string.Join(", ", ids)}. Rows show the selected cycle only.";
            Add("Inspect the parallel execution plan", $"Locate the exchange in the matching plan for {exchange.Waiter.Participant!.DisplayProcedure}. Compare actual rows per worker and rows read versus returned.",
                "A serial test can remove the exchange but leave lock waits. Compare CPU, elapsed time and blocking. Merge with any existing OPTION clause.",
                "OPTION (MAXDOP 1)", "Controlled test only · statement hint");
            if (mixed) Add("Review lock duration", "Trace the transactions blocking the parallel workers before changing parallelism.",
                "Check for remaining waits under the original concurrent workload.");
        }
        else if (queued || conversion != null && !twoKeys && !lookup)
        {
            title = conversion == null ? "Queued lock dependency" :
                conversion.Resource.Resource.Type == "pagelock" ? "Page lock conversion deadlock" : "Lock conversion deadlock";
            summary = conversion != null ? $"{LockRow.Identity(conversion.Waiter.Participant!)} requested a change to {conversion.Waiter.Request.Mode} on R{conversion.Resource.Number}."
                : "An owner entry is queued. The graph does not establish a granted lock for that entry.";
            if (page != null)
                Add("Check the page access path", $"Inspect the read and write plans for {page.Resource.Table ?? page.Resource.Label}. Separate rows on one page can conflict. Compare rows read with rows returned.",
                    "If a broad scan is confirmed, test a more selective index and compare logical reads.");
            Add("Trace the original lock requests", "Compare the granted modes with the requested modes and inspect statements earlier in each transaction.",
                "A queued request is not proof of a grant. Check the wait queue before changing isolation.");
            if (conversion?.Waiter.Request.Mode == "X" && conversion.Resource.Requests.Any(q => q.Role == "Owner" &&
                q.Request.ProcessId == conversion.Waiter.Request.ProcessId && q.Request.Mode == "S" && q.Request.RequestType == null))
                Add("Review read then update logic", "If the read always precedes an update, test an atomic conditional update or reserve the row on the initial read.",
                    "Update locks can increase blocking. Test with concurrent writers.", "WITH (UPDLOCK)", "Initial read · test only");
        }
        else if (lookup)
        {
            var reader = read!.Waiter.Participant!;
            var index = access!.Resource.Resource.IndexName;
            title = read.Resource.Resource.Type == "ridlock" ? "Heap RID lookup deadlock" : "Bookmark lookup deadlock";
            confidence = "Likely · verify plan";
            summary = $"{reader.DisplayProcedure.Split('.').Last()} held a shared lock on {index} while waiting for {read.Resource.Resource.IndexName ?? "a heap row"}. The writer needed the reader’s key.";
            evidenceTitle = $"{index} → {read.Resource.Resource.IndexName ?? "RID"}";
            var statement = reader.Process.Frames.Select(f => f.Sql).Append(reader.Process.InputBuffer)
                .FirstOrDefault(t => !string.IsNullOrWhiteSpace(t) && t != "unknown") ?? "";
            var sql = CoveringIndex.Suggest(statement, access.Resource, keys.GetValueOrDefault(access.Resource.Number));
            evidence = sql == null ? "Check for a lookup in the reader’s plan. The XML alone cannot establish index coverage."
                : "Current index metadata shows missing SELECT columns. Confirm the lookup in the captured plan.";
            bool script = sql?.StartsWith("CREATE", StringComparison.Ordinal) == true;
            Add("Test a covering index", $"Compare the SELECT list and predicates with {index}. " +
                (sql == null ? "Check for missing columns before extending this index." : script ? "Use a test copy without the existing index. Preserve its deployment options when adapting the definition." : "Test this INCLUDE list in the existing index definition, preserving its keys, filter and options."),
                "Check for lookup removal and measure the extra write cost.", sql, script ? "Suggested SQL · test copy only" : "Suggested SQL · index clause only");
            foreach (var hint in new[] { "REPEATABLEREAD", "HOLDLOCK" })
                if (reader.Preview.Contains(hint, StringComparison.OrdinalIgnoreCase))
                    Add($"Review {hint}", "This hint can retain shared locks through the transaction. Check whether that guarantee is required.",
                        "Test concurrent changes and repeat reads before relaxing isolation.");
        }
        else if (page != null)
        {
            title = "Page lock deadlock";
            summary = $"{LockRow.Identity(page.Waiter.Participant!)} requested {page.Waiter.Request.Mode} against {page.Owner.Request.Mode} on {page.Resource.Label}. Different rows on a page can conflict.";
            Add("Check page access and index selectivity", "Compare actual rows read with rows returned. If a scan touches unrelated rows, test an index aligned with the filter.",
                "A page lock alone does not prove a scan. Compare logical reads and lock duration.");
        }
        else if (path.Any(s => new[] { s.Owner.Request.Mode, s.Waiter.Request.Mode }.Any(m => m?.StartsWith("Range") == true)))
        {
            title = "Key range deadlock";
            summary = "A range lock participates in the cycle and can protect gaps as well as existing keys.";
            Add("Review range protection", "Check SERIALIZABLE and HOLDLOCK use and whether the predicate can seek a narrower range.",
                "Preserve any required protection against phantom rows.");
        }
        else
        {
            bool opposite = resources.Length == 2 && path.Length == 2 && resources.All(r => r.Resource.Type.EndsWith("lock"));
            title = twoKeys ? "Opposite key access order" : opposite ? "Opposite resource access order" : "Circular dependency";
            summary = opposite ? $"Each worker holds a resource the other needs{(sameTable ? $" on {resources[0].Table}" : "")}."
                : $"{path.Length} workers form a circular wait. Follow the selected cycle to inspect each dependency.";
            if (twoKeys)
            {
                evidence = "Both keys belong to the same index. Hashes do not establish row order.";
                if (conversion != null)
                    summary += $" {LockRow.Identity(conversion.Waiter.Participant!)} requested conversion to {conversion.Waiter.Request.Mode} on R{conversion.Resource.Number}.";
            }
            if (opposite)
                Add("Align the order of resource access", "Compare the two plans and transaction paths. Where possible, acquire overlapping resources in a consistent order.",
                    "An ORDER BY on results cannot guarantee lock order. Retest under concurrency.",
                    string.Join("\n", rows.Select(w => $"{w.Worker}    R{resources[0].Number} → R{resources[1].Number}")), "Illustrative sequence · not SQL");
            else Add("Trace the blocking chain", "Inspect the owner and waiter for each resource, including earlier statements and nested calls.",
                "Confirm the dependency that can be removed before modifying a statement.");
        }
        if (!queued && conversion != null && twoKeys && exchange == null)
            Add("Inspect the lock conversion", $"Check the original mode on R{conversion.Resource.Number} before the request for {conversion.Waiter.Request.Mode}. Trace earlier reads and updates.",
                "Do not assume a shared lock was held before the conversion.");
        if (!queued && read != null && exchange == null)
            Add("Review the writer’s transaction", $"Check how long {LockRow.Identity(read.Owner.Participant!)} keeps its X lock. Move unrelated work outside the transaction where safe.",
                "Preserve atomicity and compare blocking under concurrent reads.");
        if (queued) evidence += " Queued owner entries may not be granted.";
        return new(title, confidence, summary, victim.Length == 0 ? "" : $"VICTIM   {victim}",
            evidenceTitle, evidence, [.. rows], [.. advice]);
    }
}
