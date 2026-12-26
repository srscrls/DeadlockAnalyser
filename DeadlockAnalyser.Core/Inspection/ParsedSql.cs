using Microsoft.SqlServer.TransactSql.ScriptDom;

namespace DeadlockAnalyser.Core.Inspection;

// Keep offsets in the original SQL even when only a prefix can be parsed.
internal sealed record ParsedSql(string Text, TSqlParserToken[] Tokens, TableReferences References,
    bool Captured, bool HasErrors, bool Recovered)
{
    internal static ParsedSql Parse(string text, bool captured)
    {
        var parser = new TSql170Parser(true);
        var tree = parser.Parse(new StringReader(text), out var errors);
        var tokens = Significant(tree.ScriptTokenStream);
        bool recovered = false;
        // Deadlock frames may end partway through OPTION (MAXDOP ...).
        // Parse the intact SELECT for table references without altering the captured text.
        if (captured && errors.Count > 0 && tokens.FirstOrDefault()?.TokenType == TSqlTokenType.Select &&
            tokens.LastOrDefault(t => t.TokenType == TSqlTokenType.Option) is { } option &&
            !tokens.Any(t => t.Offset > option.Offset && t.TokenType == TSqlTokenType.Semicolon))
        {
            var prefix = parser.Parse(new StringReader(text[..option.Offset]), out var prefixErrors);
            if (prefixErrors.Count == 0 && prefix is TSqlScript { Batches.Count: 1 } script &&
                script.Batches[0].Statements is [SelectStatement])
            {
                tree = prefix;
                recovered = true;
            }
        }
        var visitor = new TableReferences();
        tree.Accept(visitor);
        return new(text, tokens, visitor, captured, errors.Count != 0, recovered);
    }

    internal static TSqlParserToken[] Tokenize(string sql)
    {
        var tokens = new TSql170Parser(true).GetTokenStream(new StringReader(sql), out var errors);
        return errors.Count == 0 ? Significant(tokens) : [];
    }

    private static TSqlParserToken[] Significant(IList<TSqlParserToken> tokens) =>
        tokens.Where(t => t.TokenType is not (TSqlTokenType.WhiteSpace or TSqlTokenType.MultilineComment
            or TSqlTokenType.SingleLineComment or TSqlTokenType.EndOfFile)).ToArray();
}
