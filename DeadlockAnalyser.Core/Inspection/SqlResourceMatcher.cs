using DeadlockAnalyser.Core.Overview;
using Microsoft.SqlServer.TransactSql.ScriptDom;

namespace DeadlockAnalyser.Core.Inspection;

internal static class SqlResourceMatcher
{
    internal static IReadOnlyList<ResourceHit> Find(ParsedSql sql, LockEntry[] locks)
    {
        var tokens = sql.Tokens;
        var visitor = sql.References;
        var hits = new List<ResourceHit>();
        foreach (var entry in locks.Where(e => !e.Exchange))
        {
            var resource = entry.Resource.Resource;
            foreach (var table in visitor.Tables)
            {
                if (resource.ObjectName == null || !Matches(table.Identifiers.Select(i => i.Value), resource.ObjectName)) continue;
                hits.Add(new(entry, table.StartOffset, table.FragmentLength));
            }
            if (!sql.Recovered && sql.HasErrors && resource.ObjectName != null)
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
            if (resource.IndexName == null || resource.ObjectName == null) continue;
            foreach (var table in visitor.Named.Where(t =>
                Matches(t.SchemaObject.Identifiers.Select(i => i.Value), resource.ObjectName)))
            foreach (var hint in table.TableHints.OfType<IndexTableHint>().SelectMany(h => h.IndexValues))
            {
                if (string.Equals(hint.Value, resource.IndexName, StringComparison.OrdinalIgnoreCase))
                    hits.Add(new(entry, hint.StartOffset, hint.FragmentLength));
            }
        }
        return hits;
    }

    private static bool Identifier(TSqlParserToken token) =>
        token.TokenType is TSqlTokenType.Identifier or TSqlTokenType.QuotedIdentifier;

    internal static bool Matches(IEnumerable<string> table, string resource)
    {
        var names = resource.Split('.').Select(x => x.Trim('[',']','"')).Reverse().ToArray();
        return table.Reverse().Zip(names).All(pair => string.IsNullOrEmpty(pair.First)
            || string.Equals(pair.First, pair.Second, StringComparison.OrdinalIgnoreCase));
    }
}
