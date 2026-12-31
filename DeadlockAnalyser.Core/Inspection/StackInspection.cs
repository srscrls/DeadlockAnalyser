using DeadlockAnalyser.Core.Sql;
using DeadlockAnalyser.Core.Models;
using DeadlockAnalyser.Core.Overview;
using DeadlockAnalyser.Core.Sources;
using Microsoft.SqlServer.TransactSql.ScriptDom;

namespace DeadlockAnalyser.Core.Inspection;

public sealed class StackInspection
{
    public Dictionary<SqlDependency, (int Depth, SqlSource? Source)> DependencyOptions { get; } = [];
    public Dictionary<LockEntry, SqlInspection[]> Dependencies { get; } = [];
    public SqlInspection[] Sources { get; }
    public Dictionary<LockEntry, StatementLock> Matches { get; } = [];

    public StackInspection(Frame[] frames, string?[] definitions, LockEntry[] locks, string? inputBuffer = null)
    {
        if (frames.Length != definitions.Length) throw new ArgumentException("Supply a definition slot for every frame.");
        if (frames.Length == 0)
        {
            frames = [new Frame(null, null, "")];
            definitions = [null];
        }
        bool inferred = false;
        if (definitions[0] == null && (string.IsNullOrWhiteSpace(frames[0].Sql) ||
            frames[0].Sql.Equals("unknown", StringComparison.OrdinalIgnoreCase)) &&
            InferRead(inputBuffer, locks) is { } read)
        {
            frames = frames.ToArray();
            definitions = definitions.ToArray();
            frames[0] = read;
            definitions[0] = inputBuffer;
            inferred = true;
        }
        Sources = frames.Select((f,i) => SqlInspection.Create(f, definitions[i], locks)).ToArray();
        if (inferred) Sources[0] = Sources[0] with
        {
            Status = "Inferred from the input buffer. The active frame has no SQL.",
            Match = StatementMatch.Partial, CanTraceCaller = false
        };
        int depth = 1;
        while (depth < frames.Length && Sources[depth].Invokes(Sources[depth-1], frames[depth-1].Procedure))
            depth++;

        // Keep caller offsets out of the child's line gutter. Only follow verified call edges.
        for (int i = 1; i < depth; i++)
        {
            var caller = Sources[i];
            if (caller.Transaction is not { } scope || caller.Match is not (StatementMatch.Exact or StatementMatch.Partial))
                continue;
            var origin = $"Inherited from Frame {i + 1} · {frames[i].Procedure} · {scope.Label}";
            for (int child = 0; child < i; child++)
                Sources[child] = Sources[child] with { InheritedTransaction = origin };
            break;
        }

        // Count all candidates before choosing one, including duplicate writes within a single frame.
        var candidates = Sources.Take(depth).SelectMany((s,i) => s.Candidates.Select(a => (Index:i, Acquisition:a))).ToArray();
        for (int i = 0; i < Sources.Length; i++)
        {
            var unique = candidates.Where(c => c.Index == i &&
                candidates.Count(other => other.Acquisition.Entry == c.Acquisition.Entry) == 1)
                .Select(c => c.Acquisition).ToArray();
            var source = Sources[i] = Sources[i] with { Acquisitions = unique };
            foreach (var a in unique)
                Matches[a.Entry] = new(i, a.Operation, a.AlternativeUpdateLines.Length > 0
                    ? $"Possible acquisition on line {a.Line}" : $"Likely acquisition on line {a.Line}",
                    source.Text[a.Start..a.End].Trim(), true);
        }

        var current = Sources[0];
        if (current.Match == StatementMatch.Unverified || current.Operation is not ("SELECT" or "UPDATE" or "DELETE" or "INSERT" or "MERGE")) return;
        foreach (var hit in current.Hits.Where(h => h.Entry.Pending && !h.Entry.Exchange &&
                     h.Offset >= current.Start && h.Offset < current.End))
        {
            var confidence = inferred ? "Inferred from input buffer" : hit.Tentative ? "Tentative" : current.Match switch
            {
                StatementMatch.Partial => "Partial match",
                StatementMatch.Exact => "Exact match",
                _ => "Captured SQL"
            };
            Matches[hit.Entry] = new(0, current.Operation, confidence, current.Text[current.Start..current.End].Trim(), hit.Tentative || current.Match == StatementMatch.Partial);
        }
    }

    public string SqlPath(LockEntry entry, string frameName)
    {
        var parts = new List<string> { SqlObjectName.ObjectLabel(frameName) };
        if (Dependencies.TryGetValue(entry, out var steps))
            parts.AddRange(steps.Select(s => s.DependencyName ?? s.Status));
        var table = entry.Resource.Table ?? SqlObjectNameParser.Parse(entry.Resource.Resource.ObjectName)?.Name;
        if (!string.IsNullOrWhiteSpace(table)) parts.Add(table);
        return string.Join(" → ", parts);
    }

    public string? TransactionReason(LockEntry entry)
    {
        if (!Matches.TryGetValue(entry, out var match) || entry.Pending && entry.Link.Role == "Owner") return null;
        var source = Sources[match.FrameIndex];
        var location = $"Frame {match.FrameIndex + 1}, line {source.StatementLine(entry)}";
        if (entry.Pending && source.InheritedTransaction != null)
            return $"The {match.Operation} in {location} requests {entry.Mode} within the caller’s transaction.";
        if (!entry.Pending && match.FrameIndex > 0 && source.Transaction is { } scope &&
            Sources[0].InheritedTransaction != null &&
            source.Acquisitions.Any(a => a.Entry == entry && a.Start >= scope.Start && a.End <= scope.End))
            return $"The {match.Operation} in {location} likely acquired {entry.Mode} inside the transaction opened on line {source.LineAt(scope.Start)}. The transaction continues into Frame 1.";
        return null;
    }

    public string Explain(LockEntry entry)
    {
        if (!Matches.TryGetValue(entry, out var match)) return Sources[0].Explain(entry);
        return string.Join(Environment.NewLine, new[] { match.Detail, TransactionReason(entry),
            Sources[match.FrameIndex].Explain(entry) }.OfType<string>());
    }

    // A batch is not an execution trace. Only suggest an active read if one SELECT names a waiting resource.
    public static Frame? InferRead(string? batch, LockEntry[] locks)
    {
        if (string.IsNullOrWhiteSpace(batch) || !locks.Any(e => e.Pending && e.Mode == "S")) return null;
        var tree = new TSql170Parser(true).Parse(new StringReader(batch), out var errors);
        if (errors.Count != 0 || tree is not TSqlScript { Batches.Count: 1 } script) return null;
        var selects = script.Batches[0].Statements.OfType<SelectStatement>().ToArray();
        if (selects.Length != 1) return null;
        var s = selects[0];
        var frame = new Frame(null, s.StartLine.ToString(), batch.Substring(s.StartOffset, s.FragmentLength));
        return SqlInspection.Create(frame, null, locks).Hits.Any(h => h.Entry.Pending && h.Entry.Mode == "S") ? frame : null;
    }
}
