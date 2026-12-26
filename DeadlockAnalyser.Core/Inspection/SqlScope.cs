using Microsoft.SqlServer.TransactSql.ScriptDom;

namespace DeadlockAnalyser.Core.Inspection;

public sealed record SqlScope(int Start, int End, string Label, bool HasEnd = true)
{
    internal static List<SqlScope> Find(TableReferences visitor, int start, int length)
    {
        var scopes = new List<SqlScope>();
        foreach (var trigger in visitor.Statements.OfType<TriggerStatementBody>())
        {
            var body = trigger.StatementList;
            if (body != null && body.StartOffset <= start && start < body.StartOffset + body.FragmentLength)
                scopes.Add(new(body.StartOffset, body.StartOffset + body.FragmentLength,
                    $"Trigger body · line {trigger.StartLine} · runs in the firing transaction"));
        }
        foreach (var block in visitor.Blocks)
        {
            if (block.Count == 0) continue;
            int blockEnd = block[^1].StartOffset + block[^1].FragmentLength;
            var begins = new Stack<BeginTransactionStatement>();
            foreach (var statement in block)
            {
                if (statement is BeginTransactionStatement begin) begins.Push(begin);
                if (statement is not (CommitTransactionStatement or RollbackTransactionStatement)) continue;
                if (statement is RollbackTransactionStatement { Name: not null }) continue;
                while (begins.TryPop(out var opening))
                {
                    if (opening.StartOffset <= start && start <= statement.StartOffset)
                    {
                        var end = statement is CommitTransactionStatement ? "COMMIT" : "ROLLBACK";
                        scopes.Add(new(opening.StartOffset, statement.StartOffset + statement.FragmentLength,
                            $"BEGIN TRANSACTION line {opening.StartLine} → {end} line {statement.StartLine} (source only)"));
                    }
                    if (statement is CommitTransactionStatement) break;
                }
            }
            foreach (var opening in begins)
                if (opening.StartOffset <= start && start < blockEnd)
                    scopes.Add(new(opening.StartOffset, Math.Min(length, blockEnd),
                        $"BEGIN TRANSACTION line {opening.StartLine} · end unknown in this block", HasEnd: false));
        }
        return scopes;
    }
}
