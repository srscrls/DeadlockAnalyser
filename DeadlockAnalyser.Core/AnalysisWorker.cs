namespace DeadlockAnalyser.Core;

public sealed record AnalysisWorker(string Worker, string Procedure, string Held, string Requested);
