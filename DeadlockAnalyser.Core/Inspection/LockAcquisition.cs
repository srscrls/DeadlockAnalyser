using DeadlockAnalyser.Core.Overview;

namespace DeadlockAnalyser.Core.Inspection;

public sealed record LockAcquisition(LockEntry Entry, int Start, int End, int Line, string Operation)
{
    public bool ActiveInsert { get; init; }
    public int[] AlternativeUpdateLines { get; init; } = [];
    private string Alternative => AlternativeUpdateLines.Length == 0 ? "" :
        (AlternativeUpdateLines.Length == 1 ? " The earlier UPDATE on line " : " Earlier UPDATEs on lines ") +
        string.Join(", ", AlternativeUpdateLines) + " could also have acquired this lock.";
    public string Summary => ActiveInsert
        ? $"The INSERT on line {Line} may still hold an X lock on a key it inserted while waiting for another key." +
          Alternative + " The graph cannot confirm which statement acquired the lock."
        : $"Likely held {Entry.Mode} lock ({Entry.Reference}) from {Operation} on line {Line}. " +
        "The table matches, but the graph cannot confirm which statement took the lock.";
}
