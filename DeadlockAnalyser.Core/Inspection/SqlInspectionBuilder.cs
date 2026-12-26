using DeadlockAnalyser.Core.Models;
using DeadlockAnalyser.Core.Overview;
using Microsoft.SqlServer.TransactSql.ScriptDom;

namespace DeadlockAnalyser.Core.Inspection;

internal static class SqlInspectionBuilder
{
    internal static SqlInspection Build(Frame frame, string? definition, LockEntry[] locks)
    {
        bool captured = definition == null;
        var text = definition ?? frame.Sql;
        var sql = ParsedSql.Parse(text, captured);
        var (start, end, match, status) = SqlStatementMatcher.Locate(sql, frame);
        var hits = SqlResourceMatcher.Find(sql, locks);
        var visitor = sql.References;
        var tokens = sql.Tokens;
        var operation = tokens.FirstOrDefault(t => t.Offset >= start && t.Offset < end &&
            t.Text.ToUpperInvariant() is "INSERT" or "UPDATE" or "DELETE" or "MERGE" or "SELECT");
        var activeOffset = captured ? tokens.FirstOrDefault()?.Offset : start;
        var active = visitor.Statements.FirstOrDefault(s => s.StartOffset == activeOffset);
        var block = active == null ? null : visitor.Blocks.FirstOrDefault(b => b.Contains(active));
        int firstLine = captured && int.TryParse(frame.Line, out int reported) &&
            reported > 0 && reported <= int.MaxValue - text.Length ? reported : 1;
        var acquisitions = LockAcquisitionDetector.Find(sql, active, start, firstLine, match, locks);
        var trigger = visitor.Statements.OfType<TriggerStatementBody>().FirstOrDefault(t =>
            t.StatementList is { } body && start >= body.StartOffset && start < body.StartOffset + body.FragmentLength);
        var target = active switch
        {
            UpdateStatement u => u.UpdateSpecification.Target,
            InsertStatement i => i.InsertSpecification.Target,
            DeleteStatement d => d.DeleteSpecification.Target,
            _ => null
        };
        return new(text, start, end, status, hits, match)
        {
            FirstLine = firstLine,
            ObjectKind = visitor.Statements.FirstOrDefault(s => s.StartOffset <= start &&
                start < s.StartOffset + s.FragmentLength && s is TriggerStatementBody or ProcedureStatementBody
                    or FunctionStatementBody or ViewStatementBody) switch
            {
                TriggerStatementBody => "Trigger",
                ProcedureStatementBody => "Procedure",
                FunctionStatementBody => "Function",
                ViewStatementBody => "View",
                _ => "SQL"
            },
            TriggerTable = trigger?.TriggerObject?.Name?.Identifiers.Select(id => id.Value).ToArray(),
            TriggerName = trigger?.Name?.Identifiers.Select(id => id.Value).ToArray(),
            TriggerEvents = trigger?.TriggerActions.Select(a => a.TriggerActionType.ToString().ToUpperInvariant()).ToArray() ?? [],
            WriteTarget = target is NamedTableReference written && !sql.HasErrors &&
                match is StatementMatch.Exact or StatementMatch.Partial
                ? written.SchemaObject.Identifiers.Select(id => id.Value).ToArray() : null,
            Operation = active switch
            {
                UpdateStatement => "UPDATE", DeleteStatement => "DELETE", InsertStatement => "INSERT",
                SelectStatement => "SELECT", MergeStatement => "MERGE", ExecuteStatement => "EXEC",
                _ => operation?.Text.ToUpperInvariant()
            },
            CalledProcedure = (active as ExecuteStatement)?.ExecuteSpecification.ExecutableEntity is ExecutableProcedureReference call
                ? call.ProcedureReference.ProcedureReference?.Name?.Identifiers.Select(id => id.Value).ToArray() : null,
            CanTraceCaller = !sql.HasErrors && block != null && match is (StatementMatch.Exact or StatementMatch.Partial) &&
                block.TakeWhile(s => s != active).All(TableReferences.IsStraightLine),
            Scopes = !sql.HasErrors && match != StatementMatch.Unverified ? SqlScopeDetector.Find(visitor, start, text.Length) : [],

            Candidates = acquisitions,
            Acquisitions = acquisitions.Where(a => acquisitions.Count(b => b.Entry == a.Entry) == 1).ToArray()
        };
    }
}
