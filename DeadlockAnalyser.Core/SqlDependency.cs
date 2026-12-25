using Microsoft.SqlServer.TransactSql.ScriptDom;

namespace DeadlockAnalyser.Core;

// Each row represents two catalog edges: module -> view/inline TVF -> base object.
public sealed record SqlDependency(string Database, string Schema, string Name, bool Function,
    string Definition, string BaseSchema, string BaseName)
{
    public string Kind => Function ? "Inline TVF" : "View";
    public string FullName => $"{Schema}.{Name}";

    private sealed class References : TSqlFragmentVisitor
    {
        public SelectStatement? Query { get; private set; }
        public override void Visit(SelectStatement node) => Query ??= node;
        public List<(SchemaObjectName Name, bool Function)> Items { get; } = [];
        public override void Visit(NamedTableReference node) => Items.Add((node.SchemaObject, false));
        public override void Visit(SchemaObjectFunctionTableReference node) => Items.Add((node.SchemaObject, true));
    }

    private static References? Parse(string text)
    {
        var tree = new TSql170Parser(true).Parse(new StringReader(text), out var errors);
        if (errors.Count != 0) return null;
        var refs = new References();
        tree.Accept(refs);
        return refs;
    }

    private bool Names(SchemaObjectName id, string schema, string name) =>
        id.ServerIdentifier == null &&
        (id.DatabaseIdentifier == null || Database.Equals(id.DatabaseIdentifier.Value, StringComparison.OrdinalIgnoreCase)) &&
        schema.Equals(id.SchemaIdentifier?.Value, StringComparison.OrdinalIgnoreCase) &&
        name.Equals(id.BaseIdentifier.Value, StringComparison.OrdinalIgnoreCase);

    public static void Apply(StackInspection stack, LockEntry[] waits, IEnumerable<SqlDependency> rows)
    {
        var active = stack.Sources[0];
        if (active.Start < 0 || active.Operation == null || active.Match == StatementMatch.Unverified ||
            Parse(active.Text) is not { } caller) return;

        foreach (var entry in waits.Where(e => e.Pending && !e.Exchange && !stack.Matches.ContainsKey(e)))
        {
            var paths = rows.Where(d => string.Equals(entry.Resource.Resource.ObjectName?.Replace("[", "").Replace("]", ""),
                $"{d.Database}.{d.BaseSchema}.{d.BaseName}", StringComparison.OrdinalIgnoreCase))
                .SelectMany(d => caller.Items.Where(r => r.Function == d.Function &&
                    r.Name.StartOffset >= active.Start && r.Name.StartOffset < active.End &&
                    d.Names(r.Name, d.Schema, d.Name)).Select(r => (Dependency: d, Reference: r.Name)))
                .Take(2).ToArray();
            // A lock report cannot identify which of two possible access paths was waiting.
            if (paths.Length != 1) continue;
            var (dependency, reference) = paths[0];
            if (Parse(dependency.Definition) is not { Query: { } query } body) continue;
            var hits = body.Items.Where(r => !r.Function &&
                    dependency.Names(r.Name, dependency.BaseSchema, dependency.BaseName))
                .Select(r => new ResourceHit(entry, r.Name.StartOffset, r.Name.FragmentLength, true)).ToArray();
            if (hits.Length == 0) continue;

            var status = $"Likely via {dependency.FullName}";
            TSqlFragment excerpt = query;
            if (query.QueryExpression is QueryParenthesisExpression wrapped && query.WithCtesAndXmlNamespaces == null)
                excerpt = wrapped.QueryExpression;
            stack.Dependencies[entry] = new SqlInspection(dependency.Definition, excerpt.StartOffset, excerpt.StartOffset + excerpt.FragmentLength,
                status, hits, StatementMatch.Partial) { ObjectKind = dependency.Kind };
            active = active with { Hits = [..active.Hits, new(entry, reference.StartOffset, reference.FragmentLength, true)] };
            stack.Sources[0] = active;
            stack.Matches[entry] = new(0, active.Operation, status, active.Text[active.Start..active.End].Trim(), true);
        }
    }
}
