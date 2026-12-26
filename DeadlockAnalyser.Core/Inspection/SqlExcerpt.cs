namespace DeadlockAnalyser.Core.Inspection;

public static class SqlExcerpt
{
    // The interval is half-open. Never carry a partial resource or statement into the excerpt.
    public static SqlInspection Slice(SqlInspection sql, int start, int end)
    {
        var text = sql.Text[start..end];
        bool active = sql.Start >= start && sql.End <= end && sql.End > sql.Start;
        return sql with
        {
            Text = text,
            FirstLine = sql.LineAt(start),
            Start = active ? sql.Start - start : -1,
            End = active ? sql.End - start : -1,
            Hits = sql.Hits.Where(h => h.Offset >= start && h.Offset + h.Length <= end)
                .Select(h => h with { Offset = h.Offset - start }).ToArray(),
            Acquisitions = sql.Acquisitions.Where(a => a.Start >= start && a.End <= end)
                .Select(a => a with { Start = a.Start - start, End = a.End - start }).ToArray(),
            Candidates = [],
            Scopes = []
        };
    }
}
