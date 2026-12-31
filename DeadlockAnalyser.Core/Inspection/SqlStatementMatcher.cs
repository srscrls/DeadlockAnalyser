using DeadlockAnalyser.Core.Models;
using Microsoft.SqlServer.TransactSql.ScriptDom;

namespace DeadlockAnalyser.Core.Inspection;

internal static class SqlStatementMatcher
{
    internal static (int Start, int End, StatementMatch Match, string Status) Locate(
        ParsedSql sql, Frame frame)
    {
        if (sql.Recovered)
            return (0, sql.Text.Length, StatementMatch.Partial, "Captured SELECT with an incomplete OPTION clause.");

        var result = sql.Captured
            ? (0, sql.Text.Length, StatementMatch.Captured, "Captured SQL from the deadlock report.")
            : MatchDefinition(sql, frame);
        var (start, end, match, status) = result;
        if (sql.HasErrors) status += " Incomplete parse. Keyword-based matches are tentative.";
        return (start, end, match, status);
    }

    private static (int, int, StatementMatch, string) MatchDefinition(ParsedSql sql, Frame frame)
    {
        int start = -1, end = -1;
        StatementMatch match;
        string status;
        var text = sql.Text;
        var needle = ParsedSql.Tokenize(frame.Sql);
        int.TryParse(frame.Line, out int line);
        var matches = FindCandidates(sql, needle, line);
        var candidates = matches.Count > 1 ? matches.Where(m => m.Line == line).ToList() : matches;
        if (candidates.Count == 1)
        {
            var candidate = candidates[0];
            start = candidate.Start;
            end = candidate.End;
            match = candidate.Kind;
            status = match == StatementMatch.Exact
                ? $"Exact match at line {candidate.Line} in the current definition."
                : $"Partial match at line {candidate.Line}. Captured SQL may be truncated. Verify the highlighted statement against the current definition.";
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
        return (start, end, match, status);
    }

    private static List<(int Line, int Start, int End, StatementMatch Kind)> FindCandidates(
        ParsedSql sql, TSqlParserToken[] needle, int line)
    {
        var tokens = sql.Tokens;
        var matches = new List<(int Line, int Start, int End, StatementMatch Kind)>();
        if (needle.Length == 0) return matches;
        for (int i = 0; i <= tokens.Length - needle.Length; i++)
        {
            var first = tokens[i];
            if (!sql.References.StatementEnds.TryGetValue(first.Offset, out int limit)) continue;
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
                if (needle.Length < 4 || sql.HasErrors) continue;
                // A scripted header may shift line numbers. Allow one line of drift only
                // for a long statement missing just the end of its final word.
                if (first.Line != line && (line <= 0 || Math.Abs(first.Line - line) != 1 ||
                    needle.Length < 10 || last != tail || j == needle.Length)) continue;
                if (j != needle.Length && !IsTruncatedWord(needle[j], tokens[last])) continue;
                kind = StatementMatch.Partial;
            }
            matches.Add((first.Line, first.Offset, tokens[tail].Offset + tokens[tail].Text.Length, kind));
        }
        return matches;
    }

    private static bool IsTruncatedWord(TSqlParserToken prefix, TSqlParserToken full)
    {
        // Truncation can change the token kind, e.g. OrderSourceId becomes the keyword Or.
        static bool IsWord(TSqlParserToken token) =>
            token.TokenType == TSqlTokenType.Identifier || token.IsKeyword();

        return (IsWord(prefix) && IsWord(full) ||
                prefix.TokenType == TSqlTokenType.Variable && full.TokenType == TSqlTokenType.Variable)
            && full.Text.StartsWith(prefix.Text, StringComparison.Ordinal);
    }
}
