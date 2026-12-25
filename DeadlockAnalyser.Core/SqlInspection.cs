using Microsoft.SqlServer.TransactSql.ScriptDom;

namespace DeadlockAnalyser.Core;

public sealed record SqlInspection(string Text, int Start, int End, string Status,
    IReadOnlyList<ResourceHit> Hits, StatementMatch Match)
{
    public bool Confirmed => Match is StatementMatch.Exact or StatementMatch.Captured;

    public static SqlInspection Create(Frame frame, string? definition, LockEntry[] locks)
    {
        var text = definition ?? frame.Sql;
        var parser = new TSql170Parser(true);
        var tree = parser.Parse(new StringReader(text), out var errors);
        var tokens = Significant(tree.ScriptTokenStream);
        int start = 0, end = text.Length;
        var visitor = new TableReferences();
        tree.Accept(visitor);
        var match = StatementMatch.Captured;
        string status = "Captured SQL from the deadlock report.";
        if (definition != null)
        {
            start = end = -1;
            var needle = Significant(parser.GetTokenStream(new StringReader(frame.Sql), out var lexicalErrors));
            int.TryParse(frame.Line, out int line);
            var matches = new List<(int Line, int Start, int End, StatementMatch Kind)>();
            if (needle.Length > 0 && lexicalErrors.Count == 0)
            {
                for (int i = 0; i <= tokens.Length - needle.Length; i++)
                {
                    var first = tokens[i];
                    if (!visitor.StatementEnds.TryGetValue(first.Offset, out int limit)) continue;
                    int last = i + needle.Length - 1;
                    if (tokens[last].Offset >= limit) continue;
                    int j = 0;
                    while (j < needle.Length && tokens[i+j].Text == needle[j].Text) j++;
                    if (j < needle.Length - 1) continue;
                    int tail = last;
                    while (tail + 1 < tokens.Length && tokens[tail+1].Offset < limit) tail++;
                    if (tail > last && tokens[tail].Text == ";") tail--;

                    var kind = StatementMatch.Exact;
                    if (j != needle.Length || last != tail)
                    {
                        // Only infer a suffix on the reported line with substantial prefix evidence.
                        if (first.Line != line || needle.Length < 4 || errors.Count != 0) continue;
                        if (j != needle.Length && (needle[j].TokenType is not (TSqlTokenType.Variable or TSqlTokenType.Identifier) ||
                            needle[j].TokenType != tokens[last].TokenType ||
                            !tokens[last].Text.StartsWith(needle[j].Text, StringComparison.Ordinal))) continue;
                        kind = StatementMatch.Partial;
                    }
                    matches.Add((first.Line, first.Offset, tokens[tail].Offset + tokens[tail].Text.Length, kind));
                }
            }
            var candidates = matches.Count > 1 ? matches.Where(m => m.Line == line).ToList() : matches;
            if (candidates.Count == 1)
            {
                var candidate = candidates[0];
                start = candidate.Start;
                end = candidate.End;
                match = candidate.Kind;
                status = match == StatementMatch.Exact
                    ? $"Exact match at line {candidate.Line} in the current definition."
                    : $"Partial match at line {line}. Captured SQL may be truncated. Verify the highlighted statement against the current definition.";
            }
            else
            {
                match = StatementMatch.Unverified;
                status = matches.Count > 1 ? "Multiple possible matches." : "Captured SQL did not match the current definition.";
                if (line > 0)
                {
                    int offset = 0;
                    for (int n = 1; n < line && offset >= 0; n++)
                    {
                        int newline = text.IndexOf('\n', offset);
                        offset = newline < 0 ? -1 : newline + 1;
                    }
                    if (offset >= 0 && offset < text.Length)
                    {
                        start = offset;
                        int newline = text.IndexOf('\n', start);
                        end = newline < 0 ? text.Length : newline;
                        status += $" Line {line} is an unverified location.";
                    }
                }
            }
        }

        var hits = new List<ResourceHit>();
        foreach (var entry in locks.Where(e => !e.Exchange))
        {
            var resource = entry.Resource.Resource;
            foreach (var table in visitor.Tables)
            {
                if (resource.ObjectName == null || !Matches(table.Identifiers.Select(i => i.Value), resource.ObjectName)) continue;
                hits.Add(new(entry, table.StartOffset, table.FragmentLength));
            }
            if (errors.Count > 0 && resource.ObjectName != null)
            {
                // A truncated frame may have no syntax tree. Only consider names
                // after table-introducing keywords, never arbitrary text.
                for (int i = 1; i < tokens.Length; i++)
                {
                    if (tokens[i-1].Text.ToUpperInvariant() is not ("FROM" or "JOIN" or "UPDATE" or "INTO" or "INSERT" or "MERGE")) continue;
                    if (!Identifier(tokens[i])) continue;
                    int last = i;
                    while (last + 2 < tokens.Length && tokens[last+1].Text == "." && Identifier(tokens[last+2])) last += 2;
                    var components = tokens[i..(last+1)].Where(Identifier).Select(t => t.Text.Trim('[',']','"'));
                    if (!Matches(components, resource.ObjectName) || hits.Any(h => h.Entry == entry && h.Offset == tokens[i].Offset)) continue;
                    hits.Add(new(entry, tokens[i].Offset, tokens[last].Offset + tokens[last].Text.Length - tokens[i].Offset, true));
                }
            }
            if (resource.IndexName == null) continue;
            for (int i = 2; i < tokens.Length; i++)
            {
                if (!Identifier(tokens[i]) || tokens[i-1].Text is not ("(" or "=") ||
                    !tokens[i-2].Text.Equals("INDEX", StringComparison.OrdinalIgnoreCase)) continue;
                if (string.Equals(tokens[i].Text.Trim('[',']','"'), resource.IndexName, StringComparison.OrdinalIgnoreCase))
                    hits.Add(new(entry, tokens[i].Offset, tokens[i].Text.Length));
            }
        }
        if (errors.Count > 0) status += " Incomplete parse. Keyword-based matches are tentative.";
        var operation = tokens.FirstOrDefault(t => t.Offset >= start && t.Offset < end &&
            t.Text.ToUpperInvariant() is "INSERT" or "UPDATE" or "DELETE" or "MERGE" or "SELECT");
        var active = visitor.Statements.FirstOrDefault(s => s.StartOffset == (definition == null ? tokens.FirstOrDefault()?.Offset : start));
        var block = active == null ? null : visitor.Blocks.FirstOrDefault(b => b.Contains(active));
        var acquisitions = errors.Count == 0 && match is StatementMatch.Exact or StatementMatch.Partial
            ? FindAcquisitions(visitor, start, locks) : [];
        int firstLine = match == StatementMatch.Captured && int.TryParse(frame.Line, out int reported) &&
            reported > 0 && reported <= int.MaxValue - text.Length ? reported : 1;
        if (errors.Count == 0 && active != null && match != StatementMatch.Unverified &&
            (definition != null || visitor.Statements.Count == 1))
            acquisitions.AddRange(ActiveKeyLocks(active, locks).Select(a => a with { Line = firstLine - 1 + a.Line }));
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
            WriteTarget = target is NamedTableReference written && errors.Count == 0 &&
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
            CanTraceCaller = errors.Count == 0 && block != null && match is (StatementMatch.Exact or StatementMatch.Partial) &&
                block.TakeWhile(s => s != active).All(IsStraightLine),
            Scopes = errors.Count == 0 && match != StatementMatch.Unverified ? SqlScope.Find(visitor, start, text.Length) : [],

            Candidates = acquisitions,
            Acquisitions = acquisitions.Where(a => acquisitions.Count(b => b.Entry == a.Entry) == 1).ToArray()
        };
    }

    internal IReadOnlyList<LockAcquisition> Candidates { get; init; } = [];
    public IReadOnlyList<SqlScope> Scopes { get; init; } = [];
    private string[]? TriggerTable { get; init; }
    private string[]? TriggerName { get; init; }
    private string[] TriggerEvents { get; init; } = [];
    private string[]? WriteTarget { get; init; }
    public string ObjectKind { get; init; } = "SQL";
    public bool IsTrigger => TriggerTable != null;

    internal bool Invokes(SqlInspection child, string? callee)
    {
        if (callee == null || !child.CanTraceCaller) return false;
        if (CalledProcedure != null) return Matches(CalledProcedure, callee);
        // Trigger calls have no EXEC. Verify the actual trigger, firing table and DML event.
        return child.TriggerName != null && Matches(child.TriggerName, callee) &&
            child.TriggerTable != null && WriteTarget != null &&
            WriteTarget.Reverse().Zip(child.TriggerTable.Reverse()).All(p =>
                string.Equals(p.First, p.Second, StringComparison.OrdinalIgnoreCase)) &&
            Operation != null && child.TriggerEvents.Contains(Operation);
    }

    internal string[]? CalledProcedure { get; init; }
    internal bool CanTraceCaller { get; init; }

    private static bool IsStraightLine(TSqlStatement s) =>
        s is UpdateStatement or InsertStatement or DeleteStatement or MergeStatement
            or SelectStatement or WaitForStatement or SetVariableStatement or DeclareVariableStatement or PredicateSetStatement;

    public IReadOnlyList<LockAcquisition> Acquisitions { get; init; } = [];

    // One statement can already own a key while waiting on another key in the same index.
    // Only attribute writes to the actual target and shared reads to a SELECT source.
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
        foreach (var entry in locks.Where(e => !e.Pending && e.Mode == mode))
        {
            var resource = entry.Resource.Resource;
            if (resource.Type != "keylock" || resource.ObjectName is not { } name ||
                !tables.Tables.Any(t => Matches(t.Identifiers.Select(id => id.Value), name))) continue;
            bool sameIndex = locks.Any(w => w.Link.Role == "Waiter" && w.Mode == mode &&
                w.Link.Request.ProcessId == entry.Link.Request.ProcessId && w.Number != entry.Number &&
                w.Resource.Resource.Type == "keylock" && w.Resource.Resource.ObjectName == name &&
                w.Resource.Resource.IndexName == resource.IndexName &&
                w.Resource.Resource.Attributes.GetValueOrDefault("hobtid") == resource.Attributes.GetValueOrDefault("hobtid"));
            if (sameIndex)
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
            .TakeWhile(IsStraightLine)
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
                        Matches(table.SchemaObject.Identifiers.Select(i => i.Value), name),
                    "S" or "IS" => statement is SelectStatement && visitor.Tables.Any(t =>
                        t.StartOffset >= statement.StartOffset && t.StartOffset < end &&
                        Matches(t.Identifiers.Select(i => i.Value), name)),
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

    public int FirstLine { get; init; } = 1;
    public string? Operation { get; init; }

    private static bool Identifier(TSqlParserToken token) =>
        token.TokenType is TSqlTokenType.Identifier or TSqlTokenType.QuotedIdentifier;

    private static TSqlParserToken[] Significant(IList<TSqlParserToken> tokens) =>
        tokens.Where(t => t.TokenType is not (TSqlTokenType.WhiteSpace or TSqlTokenType.MultilineComment
            or TSqlTokenType.SingleLineComment or TSqlTokenType.EndOfFile)).ToArray();

    internal static bool Matches(IEnumerable<string> table, string resource)
    {
        var names = resource.Split('.').Select(x => x.Trim('[',']','"')).Reverse().ToArray();
        return table.Reverse().Zip(names).All(pair => string.IsNullOrEmpty(pair.First)
            || string.Equals(pair.First, pair.Second, StringComparison.OrdinalIgnoreCase));
    }

    private static string Purpose(string? operation, string mode)
    {
        if (operation == "SELECT")
            return mode is "S" or "IS"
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

    public string TooltipExplanation(LockEntry entry)
    {
        var reason = Explain(entry);
        var acquisition = Acquisitions.FirstOrDefault(a => a.Entry == entry);
        if (acquisition == null) return reason;
        var sql = Text[acquisition.Start..acquisition.End].Trim();
        return reason + Environment.NewLine + (sql.Length > 360 ? sql[..360] + "…" : sql);
    }

    public string Explain(LockEntry e)
    {
        if (e.Exchange)
            return $"Parallel workers coordinate at plan node {e.Resource.Resource.NodeId}. {e.Location}. This is an exchange dependency, not a lock.";
        string reason = e.Mode switch
        {
            "S" => "Shared (S) protects data being read from conflicting writes.",
            "U" => "Update (U) reserves a candidate for modification while SQL Server checks which rows qualify.",
            "X" => "Exclusive (X) protects a modification to data or an index entry against conflicting access.",
            "IX" => "Intent exclusive (IX) signals planned or existing writes at a finer level, such as keys on a page.",
            "IS" => "Intent shared (IS) signals reads protected by locks lower in the resource hierarchy.",
            "IU" => "Intent update (IU) signals update locks lower in the hierarchy.",
            "SIX" => "Shared with intent exclusive (SIX) protects a read while permitting finer-grained updates by this transaction.",
            "Sch-S" => "Schema stability protects the object definition during compilation or execution.",
            "Sch-M" => "Schema modification requires exclusive access to change the object definition.",
            _ => $"Mode {e.Mode} is recorded. Its purpose cannot be inferred from this report."
        };
        reason += e.Resource.Resource.Type switch
        {
            "keylock" => " This lock covers an index key.",
            "pagelock" => " This lock covers a page, so different rows on that page can conflict.",
            "objectlock" => " This lock applies at object scope. Intent locks signal finer-grained activity.",
            "ridlock" => " This identifies a row in a heap.",
            _ => ""
        };
        if (Acquisitions.FirstOrDefault(a => a.Entry == e) is { } acquisition)
            return $"{acquisition.Summary} {Purpose(acquisition.Operation, e.Mode)} {reason}";
        var hit = Hits.FirstOrDefault(h => h.Entry == e && h.Offset >= Start && h.Offset < End);
        string context = Match == StatementMatch.Partial && hit != null
            ? "Partial SQL match on this resource."
            : !Confirmed || hit == null
            ? "No verified name match in this statement. Check earlier statements, triggers and the execution plan."
            : hit.Tentative ? "A partial SQL fragment suggests a name match. Verify it in the plan."
            : $"The captured {Operation ?? "SQL"} references this resource by name.";
        if (hit != null && Match != StatementMatch.Unverified && !hit.Tentative && e.Pending)
            context += " " + Purpose(Operation, e.Mode);
        if (!e.Pending) context += " The current statement may have inherited this lock from earlier work.";
        if (e.Link.Request.RequestType == "convert") context += " The worker requested a mode change.";
        if (e.Link.Role == "Owner" && e.Pending) context += " The owner list shows a queued request, not proof of a grant.";
        return $"{context} {reason}";
    }
}
