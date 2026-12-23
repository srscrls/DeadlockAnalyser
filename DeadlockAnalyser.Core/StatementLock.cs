namespace DeadlockAnalyser.Core;

public sealed record StatementLock(int FrameIndex, string Operation, string Confidence, string Sql, bool Inferred)
{
    public string Typical => Operation switch
    {
        "SELECT" => "S for reads, IS at higher levels",
        "UPDATE" or "DELETE" => "U while qualifying rows, X for writes, IX at higher levels",
        "INSERT" => "X for inserts, IX at higher levels",
        "MERGE" => "S or U while matching, X and IX for writes",
        _ => "Plan dependent"
    };

    public string Detail => $"{Operation} · {Confidence} · Frame {FrameIndex + 1}\n" +
        $"Typical modes · {Typical}. Plans, hints and isolation can change these.\n" +
        (Sql.Length > 360 ? Sql[..360] + "…" : Sql);
}
