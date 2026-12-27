using DeadlockAnalyser.Core.Sql;
using DeadlockAnalyser.Core.Models;
using DeadlockAnalyser.Core.Overview;

namespace DeadlockAnalyser.Core.Inspection;

public sealed record SqlInspection(string Text, int Start, int End, string Status,
    IReadOnlyList<ResourceHit> Hits, StatementMatch Match)
{
    public bool Confirmed => Match is StatementMatch.Exact or StatementMatch.Captured;

    public static SqlInspection Create(Frame frame, string? definition, LockEntry[] locks) =>
        SqlInspectionBuilder.Build(frame, definition, locks);

    internal IReadOnlyList<LockAcquisition> Candidates { get; init; } = [];
    public IReadOnlyList<SqlScope> Scopes { get; init; } = [];
    public string? InheritedTransaction { get; init; }
    public SqlScope? Transaction => Scopes.FirstOrDefault(s => !s.IsTrigger);
    internal string[]? TriggerTable { get; init; }
    internal string[]? TriggerName { get; init; }
    internal string[] TriggerEvents { get; init; } = [];
    internal string[]? WriteTarget { get; init; }
    public string? DependencyName { get; init; }
    public string ObjectKind { get; init; } = "SQL";
    public bool IsTrigger => TriggerTable != null;

    internal bool Invokes(SqlInspection child, string? callee)
    {
        if (callee == null || !child.CanTraceCaller) return false;
        if (CalledProcedure != null) return SqlObjectNameMatcher.Matches(CalledProcedure, callee);
        // Trigger calls have no EXEC. Verify the actual trigger, firing table and DML event.
        return child.TriggerName != null && SqlObjectNameMatcher.Matches(child.TriggerName, callee) &&
            child.TriggerTable != null && WriteTarget != null &&
            SqlObjectNameMatcher.Matches(SqlObjectNameParser.FromParts(WriteTarget),
                SqlObjectNameParser.FromParts(child.TriggerTable)) &&
            Operation != null && child.TriggerEvents.Contains(Operation);
    }

    internal string[]? CalledProcedure { get; init; }
    internal bool CanTraceCaller { get; init; }

    public IReadOnlyList<LockAcquisition> Acquisitions { get; init; } = [];

    public int FirstLine { get; init; } = 1;

    // Offsets are relative to Text. The gutter and lock descriptions use original SQL lines.
    public int LineAt(int offset)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(offset);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(offset, Text.Length);
        int line = FirstLine;
        for (int i = 0; i < offset; i++)
            if (Text[i] == '\n' || Text[i] == '\r' && (i + 1 == Text.Length || Text[i + 1] != '\n'))
                line++;
        return line;
    }

    public int? StatementLine(LockEntry entry) =>
        Acquisitions.FirstOrDefault(a => a.Entry == entry)?.Line ??
        (Start >= 0 ? LineAt(Start) : null);

    public string? Operation { get; init; }

    public string Explain(LockEntry entry) => SqlLockExplanation.Explain(this, entry);
}
