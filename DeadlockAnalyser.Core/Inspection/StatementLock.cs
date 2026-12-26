using DeadlockAnalyser.Core.Models;

namespace DeadlockAnalyser.Core.Inspection;

public sealed record StatementLock(int FrameIndex, string Operation, string Confidence, string Sql, bool Inferred)
{
    public IReadOnlyList<(string Mode, string Purpose)> TypicalModes => Operation switch
    {
        "SELECT" => [("S", "For reads"), ("IS", "At higher levels, such as the table")],
        "UPDATE" or "DELETE" => [("U", "While checking which rows qualify"), ("X", "For writes"),
            ("IX", "At higher levels, such as the table")],
        "INSERT" => [("X", "For inserts"), ("IX", "At higher levels, such as the table")],
        "MERGE" => [("S or U", "While matching rows"), ("X", "For writes"), ("IX", "At higher levels")],
        _ => []
    };

    public string Typical => TypicalModes.Count == 0 ? "Plan dependent" :
        string.Join(", ", TypicalModes.Select(m => $"{m.Mode} {char.ToLowerInvariant(m.Purpose[0])}{m.Purpose[1..]}"));

    public string Detail => $"{Operation} · {Confidence} · Frame {FrameIndex + 1}\n" +
        $"Typical modes · {Typical}. Plans, hints and isolation can change these.\n" +
        (Sql.Length > 360 ? Sql[..360] + "…" : Sql);
}
