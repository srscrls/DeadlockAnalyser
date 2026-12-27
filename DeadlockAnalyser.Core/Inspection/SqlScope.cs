namespace DeadlockAnalyser.Core.Inspection;

public sealed record SqlScope(int Start, int End, string Label, bool HasEnd = true, bool IsTrigger = false);
