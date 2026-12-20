namespace DeadlockAnalyser.Core;

public record Frame(string? Procedure, string? Line, string Sql);
