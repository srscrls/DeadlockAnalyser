namespace DeadlockAnalyser.Core.Comparison;

public record PatternGroup(string Category, string Value, Snapshot[] Matches)
{
    public int Count => Matches.Length;
}
