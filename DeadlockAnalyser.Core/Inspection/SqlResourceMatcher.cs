using DeadlockAnalyser.Core.Sql;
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
            var captured = SqlObjectNameParser.Parse(resource.ObjectName);
            if (captured == null) continue;
            bool Matches(SchemaObjectName table) => SqlObjectNameMatcher.Matches(
                SqlObjectNameParser.FromParts(table.Identifiers.Select(i => i.Value).ToArray()), captured);
            foreach (var table in visitor.Tables)
            {
                if (!Matches(table)) continue;
                hits.Add(new(entry, table.StartOffset, table.FragmentLength));
            }
            if (!sql.Recovered && sql.HasErrors)
            {
                // A truncated frame may have no syntax tree. Only consider names
                // after table-introducing keywords, never arbitrary text.
                for (int i = 1; i < tokens.Length; i++)
                {
                    if (tokens[i-1].Text.ToUpperInvariant() is not ("FROM" or "JOIN" or "UPDATE" or "INTO" or "INSERT" or "MERGE")) continue;
                    if (!IsIdentifier(tokens[i])) continue;
                    int last = i;
                    while (last + 2 < tokens.Length && tokens[last+1].Text == "." && IsIdentifier(tokens[last+2])) last += 2;
                    var end = tokens[last].Offset + tokens[last].Text.Length;
                    var reference = SqlObjectNameParser.FromParts(tokens[i..(last + 1)].Where(IsIdentifier)
                        .Select(t => Identifier.DecodeIdentifier(t.Text, out _)).ToArray());
                    if (!SqlObjectNameMatcher.Matches(reference, captured) || hits.Any(h => h.Entry == entry && h.Offset == tokens[i].Offset)) continue;
                    hits.Add(new(entry, tokens[i].Offset, end - tokens[i].Offset, true));
                }
            }
            if (resource.IndexName == null) continue;
            foreach (var table in visitor.Named.Where(t => Matches(t.SchemaObject)))
            foreach (var hint in table.TableHints.OfType<IndexTableHint>().SelectMany(h => h.IndexValues))
            {
                if (string.Equals(hint.Value, resource.IndexName, StringComparison.OrdinalIgnoreCase))
                    hits.Add(new(entry, hint.StartOffset, hint.FragmentLength));
            }
        }
        return hits;
    }

    private static bool IsIdentifier(TSqlParserToken token) =>
        token.TokenType is TSqlTokenType.Identifier or TSqlTokenType.QuotedIdentifier;
}
