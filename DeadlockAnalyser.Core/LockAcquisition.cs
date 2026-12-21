namespace DeadlockAnalyser.Core;

public sealed record LockAcquisition(LockEntry Entry, int Start, int End, int Line, string Operation)
{
    public string Summary => $"Likely held {Entry.Mode} lock ({Entry.Reference}) from {Operation} on line {Line}. " +
        "This earlier statement references the same table. The report cannot confirm the row or acquisition history.";
}
