using System.Xml.Linq;
using DeadlockAnalyser.Core.Inspection;
using DeadlockAnalyser.Core.Models;
using DeadlockAnalyser.Core.Overview;
using DeadlockAnalyser.Core.Resources.Keys;
using Microsoft.SqlServer.TransactSql.ScriptDom;

namespace DeadlockAnalyser.Core.Analysis;

public static class CoveringIndex
{
    // Accept only a direct projection from one named table. Never replay captured SQL.
    public static string? Suggest(string sql, ResourceDetails access, KeyCandidate? key)
    {
        if (key?.IndexColumns is not { Length: > 0 } xml || access.Table == null) return null;
        var parser = new TSql170Parser(true);
        var text = sql.Trim();
        var tree = parser.Parse(new StringReader(text), out var errors);
        if (errors.Count != 0 && text.Contains("OPTION", StringComparison.OrdinalIgnoreCase))
            tree = parser.Parse(new StringReader(text + ")"), out errors);
        if (errors.Count != 0 || tree is not TSqlScript { Batches: [{ Statements:
            [SelectStatement { QueryExpression: QuerySpecification query, WithCtesAndXmlNamespaces: null }] }] }
            || query.FromClause?.TableReferences is not [NamedTableReference table]
            || table.SchemaObject.BaseIdentifier.Value != access.Table
            || table.SchemaObject.SchemaIdentifier?.Value != access.Schema
            || table.SchemaObject.ServerIdentifier != null
            || table.SchemaObject.DatabaseIdentifier is { } db && db.Value != access.Database) return null;

        var columns = XElement.Parse(xml).Elements().ToArray();
        var missing = new List<string>();
        foreach (var item in query.SelectElements)
        {
            if (item is not SelectScalarExpression { Expression: ColumnReferenceExpression col }
                || col.MultiPartIdentifier?.Identifiers is not { Count: > 0 } ids) return null;
            var name = ids[^1].Value;
            var current = columns.FirstOrDefault(c => (string?)c.Attribute("name") == name);
            if (current == null) return null;
            if ((string?)current.Attribute("covered") == "1") continue;
            if ((string?)current.Attribute("eligible") != "1") return null;
            if (!missing.Contains(name)) missing.Add(name);
        }
        if (missing.Count == 0) return null;
        static string Quote(string value) => "[" + value.Replace("]", "]]") + "]";
        var included = columns.Where(c => (string?)c.Attribute("included") == "1")
            .Select(c => c.Attribute("name")!.Value);
        var clause = $"INCLUDE ({string.Join(", ", included.Concat(missing).Select(Quote))})";
        // Only plain non-unique, unfiltered, unpartitioned indexes expose key ordinals.
        // Use the original name for INDEX hints, on a test copy without the existing index.
        var ordered = columns.Where(c => (int?)c.Attribute("ordinal") > 0)
            .OrderBy(c => (int)c.Attribute("ordinal")!).ToArray();
        if (ordered.Length == 0 || access.Resource.IndexName == null || access.Schema == null) return clause;
        var names = ordered.Select(c => Quote(c.Attribute("name")!.Value) +
            ((string?)c.Attribute("descending") == "1" ? " DESC" : ""));
        return $"CREATE NONCLUSTERED INDEX {Quote(access.Resource.IndexName)}\n" +
            $"ON {Quote(access.Schema)}.{Quote(access.Table)} ({string.Join(", ", names)})\n{clause};";
    }
}
