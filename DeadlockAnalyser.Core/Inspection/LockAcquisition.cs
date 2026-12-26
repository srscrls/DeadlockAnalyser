using DeadlockAnalyser.Core.Overview;

namespace DeadlockAnalyser.Core.Inspection;

public sealed record LockAcquisition(LockEntry Entry, int Start, int End, int Line, string Operation)
{
    public string Summary => $"Likely held {Entry.Mode} lock ({Entry.Reference}) from {Operation} on line {Line}. " +
        "The table matches, but the graph cannot confirm which statement took the lock.";
}
