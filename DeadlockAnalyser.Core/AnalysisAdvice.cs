namespace DeadlockAnalyser.Core;

public sealed record AnalysisAdvice(string Title, string Reason, string Check, string? Code, string? Label, bool Expanded);
