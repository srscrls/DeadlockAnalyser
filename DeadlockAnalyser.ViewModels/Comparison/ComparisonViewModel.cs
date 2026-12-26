using DeadlockAnalyser.Core.Comparison;

namespace DeadlockAnalyser.ViewModels.Comparison;

public sealed class ComparisonViewModel(PatternGroup? group)
{
    public string Pattern => group?.Value ?? "";
    public Snapshot[] Matches { get; } = group?.Matches ?? [];
    public Snapshot? InitialLeft => Matches.FirstOrDefault();
    public Snapshot? InitialRight => Matches.ElementAtOrDefault(1);
    public ComparisonField[] Differences { get; private set; } = [];
    public string Hint { get; private set; } = "";

    public void Compare(Snapshot? left, Snapshot? right)
    {
        Differences = left != null && right != null ? ComparisonBatch.Compare(left, right).ToArray() : [];
        Hint = left == null ? "Open XML or XDL files to compare graphs." :
            right == null ? "Select at least two distinct graphs when opening files." :
            left == right ? "Both selections refer to the same graph." : "Select a pattern to limit both lists to matching graphs.";
    }
}
