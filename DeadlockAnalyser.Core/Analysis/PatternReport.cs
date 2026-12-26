using DeadlockAnalyser.Core.Sql;
using DeadlockAnalyser.Core.Cycles;
using DeadlockAnalyser.Core.Overview;
using DeadlockAnalyser.Core.Resources.Keys;

namespace DeadlockAnalyser.Core.Analysis;

public sealed record PatternReport(string Title, string Confidence, string Summary, string Victim,
    string EvidenceTitle, string Evidence, AnalysisWorker[] Workers, AnalysisAdvice[] Advice)
{
    public static PatternReport Build(CycleStep[] path, IReadOnlyDictionary<int, KeyCandidate> keys)
    {
        var facts = new CycleFacts(path);
        var pattern = PatternDetector.Detect(facts);
        var sql = pattern is DeadlockPattern.BookmarkLookup or DeadlockPattern.HeapLookup
            ? SqlSuggestions.CoveringIndexFor(facts, keys) : null;
        var advice = RecommendationBuilder.Build(pattern, facts, sql);
        var resources = facts.Resources;
        var conversion = facts.Conversion;
        var victims = path.Select(s => s.Waiter.Participant!).Where(p => p.IsVictim).Select(LockRow.Identity);
        var victim = string.Join(", ", victims);
        string title, summary, confidence = "Captured cycle";
        var evidenceTitle = string.Join(" · ", resources.Select(r => r.Resource.IndexName ?? r.Table ?? r.Resource.Type).Distinct());
        var evidence = string.Join("  •  ", resources.Select(r => $"R{r.Number} {r.Table ?? r.Target ?? r.Resource.Type}").Distinct());

        if (pattern is DeadlockPattern.MixedExchange or DeadlockPattern.ParallelExchange)
        {
            var mixed = pattern == DeadlockPattern.MixedExchange;
            var exchange = facts.Exchange!;
            var r = exchange.Resource.Resource;
            title = mixed ? "Parallel exchange and lock waits" : "Parallel exchange deadlock";
            summary = $"{LockRow.Identity(exchange.Waiter.Participant!)} waits at exchange node {r.NodeId ?? "?"}. " +
                (mixed ? "The selected worker chain also contains blocked lock requests." : "The cycle runs through parallel workers.");
            evidenceTitle = r.WaitType ?? "Exchange";
            var ids = exchange.Resource.Requests.Where(q => q.Role == "Owner").Select(q => q.Participant?.Process.Ecid ?? "?");
            evidence = $"{string.Join(", ", resources.Select(x => x.Resource.IndexName).OfType<string>().Distinct())} · Node {r.NodeId ?? "?"} · Owner ECIDs {string.Join(", ", ids)}. Rows show the selected cycle only.";
        }
        else if (pattern is DeadlockPattern.QueuedLock or DeadlockPattern.Conversion or DeadlockPattern.PageConversion)
        {
            title = pattern switch
            {
                DeadlockPattern.QueuedLock => "Queued lock dependency",
                DeadlockPattern.PageConversion => "Page lock conversion deadlock",
                _ => "Lock conversion deadlock"
            };
            summary = conversion != null ? $"{LockRow.Identity(conversion.Waiter.Participant!)} requested a change to {conversion.Waiter.Request.Mode} on R{conversion.Resource.Number}."
                : "An owner entry is queued. The graph does not establish a granted lock for that entry.";
        }
        else if (pattern is DeadlockPattern.BookmarkLookup or DeadlockPattern.HeapLookup)
        {
            var read = facts.Read!;
            var access = facts.Access!;
            var reader = read.Waiter.Participant!;
            var index = access.Resource.Resource.IndexName;
            title = pattern == DeadlockPattern.HeapLookup ? "Heap RID lookup deadlock" : "Bookmark lookup deadlock";
            confidence = "Likely · verify plan";
            summary = $"{SqlObjectName.ObjectLabel(reader.DisplayProcedure)} held a shared lock on {index} while waiting for {read.Resource.Resource.IndexName ?? "a heap row"}. The writer needed the reader’s key.";
            evidenceTitle = $"{index} → {read.Resource.Resource.IndexName ?? "RID"}";
            evidence = sql == null ? "Check for a lookup in the reader’s plan. The XML alone cannot establish index coverage."
                : "Current index metadata shows missing SELECT columns. Confirm the lookup in the captured plan.";
        }
        else if (pattern == DeadlockPattern.PageLock)
        {
            var page = facts.Page!;
            title = "Page lock deadlock";
            summary = $"{LockRow.Identity(page.Waiter.Participant!)} requested {page.Waiter.Request.Mode} against {page.Owner.Request.Mode} on {page.Resource.Label}. Different rows on a page can conflict.";
        }
        else if (pattern == DeadlockPattern.KeyRange)
        {
            title = "Key range deadlock";
            summary = "A range lock participates in the cycle and can protect gaps as well as existing keys.";
        }
        else
        {
            bool twoKeys = pattern == DeadlockPattern.OppositeKeys;
            bool opposite = twoKeys || pattern == DeadlockPattern.OppositeResources;
            title = twoKeys ? "Opposite key access order" : opposite ? "Opposite resource access order" : "Circular dependency";
            summary = opposite ? $"Each worker holds a resource the other needs{(facts.SameTable ? $" on {resources[0].Table}" : "")}."
                : $"{path.Length} workers form a circular wait. Follow the selected cycle to inspect each dependency.";
            if (twoKeys)
            {
                evidence = "Both keys belong to the same index. Hashes do not establish row order.";
                if (conversion != null)
                    summary += $" {LockRow.Identity(conversion.Waiter.Participant!)} requested conversion to {conversion.Waiter.Request.Mode} on R{conversion.Resource.Number}.";
            }
        }
        if (facts.Queued) evidence += " Queued owner entries may not be granted.";
        return new(title, confidence, summary, victim.Length == 0 ? "" : $"VICTIM   {victim}",
            evidenceTitle, evidence, WorkersFor(path, keys), advice);
    }

    private static AnalysisWorker[] WorkersFor(CycleStep[] path, IReadOnlyDictionary<int, KeyCandidate> keys)
    {
        var rows = new List<AnalysisWorker>();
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
            rows.Add(new(LockRow.Identity(worker), SqlObjectName.ObjectLabel(worker.DisplayProcedure),
                Describe(path[(i + path.Length - 1) % path.Length], true), Describe(wait, false)));
        }
        return [.. rows];
    }
}
