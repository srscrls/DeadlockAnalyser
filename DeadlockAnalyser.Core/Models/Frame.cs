namespace DeadlockAnalyser.Core.Models;

public record Frame(string? Procedure, string? Line, string Sql);
