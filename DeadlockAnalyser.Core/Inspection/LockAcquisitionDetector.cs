using DeadlockAnalyser.Core.Sql;
using DeadlockAnalyser.Core.Overview;
using Microsoft.SqlServer.TransactSql.ScriptDom;

namespace DeadlockAnalyser.Core.Inspection;

internal static class LockAcquisitionDetector
{
    internal static IReadOnlyList<LockAcquisition> Find(ParsedSql sql, TSqlStatement? active,
        int start, int firstLine, StatementMatch match, LockEntry[] locks)
    {
        var visitor = sql.References;
        var acquisitions = !sql.HasErrors && match is StatementMatch.Exact or StatementMatch.Partial
            ? FindAcquisitions(visitor, start, locks) : [];
        if ((!sql.HasErrors || sql.Recovered) && active != null && match != StatementMatch.Unverified &&
            (!sql.Captured || visitor.Statements.Count == 1))
            acquisitions.AddRange(ActiveKeyLocks(active, locks).Select(a => a with
            {
                Line = firstLine - 1 + a.Line,
                End = sql.Recovered ? sql.Text.Length : a.End
            }));
        return acquisitions;
    }

    // A lookup may retain a shared key on the access index while reading the clustered key or heap RID.
    private static bool ReadsAnotherIndex(TableReferences tables, LockEntry held, LockEntry wait)
    {
        var source = held.Resource.Resource;
        var target = wait.Resource.Resource;
        if (source.Attributes.GetValueOrDefault("dbid") != target.Attributes.GetValueOrDefault("dbid")) return false;
        if (held.Mode is not ("S" or "RangeS-S") || wait.Mode != "S" ||
            string.IsNullOrWhiteSpace(source.IndexName) || (target.Type != "ridlock" && string.IsNullOrWhiteSpace(target.IndexName)) ||
            string.Equals(source.IndexName, target.IndexName, StringComparison.OrdinalIgnoreCase)) return false;
        // An index name is scoped to its table. A self-join or a conflicting hint
        // does not identify a unique access path for this held key.
        var references = tables.Named.Where(t =>
            SqlObjectNameMatcher.Matches(t.SchemaObject.Identifiers.Select(i => i.Value), source.ObjectName!)).ToArray();
        if (references.Length != 1) return false;
        var hints = references[0].TableHints.OfType<IndexTableHint>().ToArray();
        return hints.Length == 0 || hints.SelectMany(h => h.IndexValues).Any(i =>
            string.Equals(i.Value, source.IndexName, StringComparison.OrdinalIgnoreCase));
    }

    private static IEnumerable<LockAcquisition> ActiveKeyLocks(TSqlStatement statement, LockEntry[] locks)
    {
        var tables = new TableReferences();
        string operation;
        string mode;
        switch (statement)
        {
            case UpdateStatement update when update.UpdateSpecification.Target is NamedTableReference target:
                operation = "UPDATE";
                mode = "X";
                update.UpdateSpecification.FromClause?.Accept(tables);
                var aliases = tables.Named.Where(t => target.SchemaObject.Identifiers.Count == 1 &&
                    string.Equals(t.Alias?.Value, target.SchemaObject.BaseIdentifier.Value, StringComparison.OrdinalIgnoreCase)).ToArray();
                if (aliases.Length > 1) yield break;
                tables.Tables.Clear();
                tables.Tables.Add(aliases.SingleOrDefault()?.SchemaObject ?? target.SchemaObject);
                break;
            case InsertStatement insert when insert.InsertSpecification.InsertSource is SelectInsertSource select:
                operation = "INSERT";
                mode = "S";
                select.Accept(tables);
                break;
            case SelectStatement read:
                operation = "SELECT";
                mode = "S";
                read.Accept(tables);
                break;
            default:
                yield break;
        }
        foreach (var entry in locks.Where(e => !e.Pending && (e.Mode == mode ||
                     statement is SelectStatement && e.Mode == "RangeS-S")))
        {
            var resource = entry.Resource.Resource;
            if (resource.Type != "keylock" || resource.ObjectName is not { } name ||
                !tables.Tables.Any(t => SqlObjectNameMatcher.Matches(t.Identifiers.Select(id => id.Value), name))) continue;
            bool matches = locks.Any(w => w.Link.Role == "Waiter" &&
                w.Link.Request.ProcessId == entry.Link.Request.ProcessId && w.Number != entry.Number &&
                w.Resource.Resource.Type is "keylock" or "ridlock" && SqlObjectNameMatcher.SameObject(w.Resource.Resource.ObjectName, name) &&
                (w.Mode == entry.Mode && w.Resource.Resource.IndexName == resource.IndexName &&
                 w.Resource.Resource.Attributes.GetValueOrDefault("hobtid") == resource.Attributes.GetValueOrDefault("hobtid") ||
                 statement is SelectStatement && ReadsAnotherIndex(tables, entry, w)));
            if (matches)
                yield return new(entry, statement.StartOffset, statement.StartOffset + statement.FragmentLength,
                    statement.StartLine, operation);
        }
    }

    private static List<LockAcquisition> FindAcquisitions(TableReferences visitor, int start, LockEntry[] locks)
    {
        var result = new List<LockAcquisition>();
        // Stay in the same execution block. Never infer execution across a branch or transaction boundary.
        var block = visitor.Blocks.FirstOrDefault(b => b.Any(s => s.StartOffset == start));
        if (block == null) return result;
        var preceding = block.TakeWhile(s => s.StartOffset < start).Reverse()
            .TakeWhile(TableReferences.IsStraightLine)
            .ToArray();
        foreach (var entry in locks.Where(e => !e.Pending && !e.Exchange))
        {
            if (entry.Resource.Resource.ObjectName is not string name) continue;
            LockAcquisition? candidate = null;
            foreach (var statement in preceding)
            {
                var (operation, target) = statement switch
                {
                    UpdateStatement u => ("UPDATE", u.UpdateSpecification.Target),
                    InsertStatement i => ("INSERT", i.InsertSpecification.Target),
                    DeleteStatement d => ("DELETE", d.DeleteSpecification.Target),
                    MergeStatement m => ("MERGE", m.MergeSpecification.Target),
                    _ => ("SELECT", (TableReference?)null)
                };
                int end = statement.StartOffset + statement.FragmentLength;
                bool plausible = entry.Mode switch
                {
                    "X" or "IX" or "U" or "SIX" => target is NamedTableReference table &&
                        SqlObjectNameMatcher.Matches(table.SchemaObject.Identifiers.Select(i => i.Value), name),
                    "S" or "IS" => statement is SelectStatement && visitor.Tables.Any(t =>
                        t.StartOffset >= statement.StartOffset && t.StartOffset < end &&
                        SqlObjectNameMatcher.Matches(t.Identifiers.Select(i => i.Value), name)),
                    _ => false
                };
                if (!plausible) continue;
                if (candidate != null) result.Add(candidate);
                candidate = new(entry, statement.StartOffset, end, statement.StartLine, operation);
            }
            if (candidate != null) result.Add(candidate);
        }
        return result;
    }
}
