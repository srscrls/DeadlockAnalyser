namespace DeadlockAnalyser.Core;

public record ComparisonField(string Field, string Left, string Right)
{
    public string Result => Left == Right ? "Same" : "Different";
}
