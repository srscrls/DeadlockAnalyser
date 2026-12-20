namespace DeadlockAnalyser.Core;

public record PatternGroup(string Category, string Value, Snapshot[] Matches)
{
    public int Count => Matches.Length;
}
