using DeadlockAnalyser.Core.Sql;
using DeadlockAnalyser.Core.Inspection;
using DeadlockAnalyser.Core.Models;
using DeadlockAnalyser.Core.Overview;
using Microsoft.SqlServer.TransactSql.ScriptDom;

namespace DeadlockAnalyser.Core.Sources;

public sealed record SqlDependency(string Database, string Schema, string Name, bool Function)
{
    public string Kind => Function ? "Inline TVF" : "View";
    private SqlObjectName Identity => new(Database, Schema, Name);
    public string FullName => Identity.SchemaQualified;
    public string Key => Identity.Qualified;

    private sealed class References : TSqlFragmentVisitor
    {
        public List<(SchemaObjectName Name, bool Function)> Items { get; } = [];
        public override void Visit(NamedTableReference node) => Items.Add((node.SchemaObject, false));
        public override void Visit(SchemaObjectFunctionTableReference node) => Items.Add((node.SchemaObject, true));
    }

    private static TSqlScript? Parse(string text)
    {
        var tree = new TSql170Parser(true).Parse(new StringReader(text), out var errors);
        return errors.Count == 0 ? tree as TSqlScript : null;
    }

    // A manual definition must declare the selected object, not just mention it.
    public SqlInspection Preview(string text)
    {
        var modules = Parse(text)?.Batches.SelectMany(b => b.Statements)
            .Where(s => s is ViewStatementBody or FunctionStatementBody).ToArray();
        if (modules is not [var module]) throw Invalid();
        var (id, query) = module switch
        {
            ViewStatementBody v when !Function => (v.SchemaObjectName, v.SelectStatement),
            FunctionStatementBody { ReturnType: SelectFunctionReturnType result } f when Function =>
                (f.Name, result.SelectStatement),
            _ => throw Invalid()
        };
        if (!Schema.Equals(id.SchemaIdentifier?.Value, StringComparison.OrdinalIgnoreCase) ||
            !Name.Equals(id.BaseIdentifier.Value, StringComparison.OrdinalIgnoreCase)) throw Invalid();
        TSqlFragment excerpt = query;
        if (query.QueryExpression is QueryParenthesisExpression wrapped && query.WithCtesAndXmlNamespaces == null)
            excerpt = wrapped.QueryExpression;
        return new(text, excerpt.StartOffset, excerpt.StartOffset + excerpt.FragmentLength,
            $"{Kind} · {FullName}", [], StatementMatch.Exact) { ObjectKind = Kind, DependencyName = Name };

        InvalidOperationException Invalid() => new($"Supply one complete {Kind} definition for {FullName}, including CREATE or ALTER and the schema.");
    }

    public static void Apply(StackInspection stack, LockEntry[] waits, string database,
        IReadOnlyDictionary<string, SqlSource> definitions)
    {
        var active = stack.Sources[0];
        if (active.Start < 0 || active.Operation == null || active.Match == StatementMatch.Unverified) return;
        var parsed = new Dictionary<SqlDependency, SqlInspection?>();
        var paths = new Dictionary<LockEntry, (ResourceHit Root, SqlInspection[] Chain)>();
        var ambiguous = new HashSet<LockEntry>();
        var targets = waits.Where(e => e.Pending && !e.Exchange && !stack.Matches.ContainsKey(e)).ToArray();
        int budget = 512;

        void Visit(SqlInspection sql, SchemaObjectName? root, List<(SqlInspection Sql, SchemaObjectName Id)> chain, HashSet<string> ancestors)
        {
            if (--budget < 0 || chain.Count >= 32) { budget = -1; return; }
            var refs = new References();
            Parse(sql.Text)?.Accept(refs);
            foreach (var (id, function) in refs.Items)
            {
                if (id.StartOffset < sql.Start || id.StartOffset >= sql.End || id.ServerIdentifier != null ||
                    id.SchemaIdentifier == null || (id.DatabaseIdentifier != null &&
                    !database.Equals(id.DatabaseIdentifier.Value, StringComparison.OrdinalIgnoreCase))) continue;
                var obj = new SqlDependency(database, id.SchemaIdentifier.Value, id.BaseIdentifier.Value, function);
                var first = root ?? id;
                bool MatchesResource(LockEntry entry) =>
                    SqlObjectNameMatcher.SameDependency(obj.Identity, entry.Resource.Resource.ObjectName);
                if (root != null && !function)
                {
                    foreach (var entry in targets.Where(MatchesResource))
                    {
                        ResourceHit Hit(SchemaObjectName n) => new(entry, n.StartOffset, n.FragmentLength, true);
                        var steps = chain.Append((Sql: sql, Id: id)).Select(s => s.Sql with
                        {
                            Hits = [Hit(s.Id)], Match = StatementMatch.Partial
                        });
                        if (!paths.TryAdd(entry, (Hit(first), steps.ToArray()))) ambiguous.Add(entry);
                    }
                }
                if (ancestors.Contains(obj.Key) || targets.Any(MatchesResource)) continue;
                definitions.TryGetValue(obj.Key, out var source);
                if (source?.Type == SqlSourceType.Table) continue;
                stack.DependencyOptions.TryAdd(obj, (chain.Count + (root == null ? 1 : 2), source));
                if (source?.Definition is not { } text) continue;
                if (!parsed.TryGetValue(obj, out var child))
                {
                    try { child = obj.Preview(text); }
                    catch (InvalidOperationException) { child = null; }
                    parsed[obj] = child;
                }
                if (child == null || budget < 0) continue;
                ancestors.Add(obj.Key);
                if (root != null) chain.Add((sql, id));
                Visit(child, first, chain, ancestors);
                if (root != null) chain.RemoveAt(chain.Count - 1);
                ancestors.Remove(obj.Key);
            }
        }

        Visit(active, null, [], new(StringComparer.OrdinalIgnoreCase));
        if (budget < 0) return;
        foreach (var (entry, path) in paths)
        {
            if (ambiguous.Contains(entry)) continue;
            stack.Dependencies[entry] = path.Chain;
            active = active with { Hits = [..active.Hits, path.Root] };
            stack.Sources[0] = active;
            string status = "Likely via " + string.Join(" → ", path.Chain.Select(s => s.Status));
            stack.Matches[entry] = new(0, active.Operation, status, active.Text[active.Start..active.End].Trim(), true);
        }
    }
}
