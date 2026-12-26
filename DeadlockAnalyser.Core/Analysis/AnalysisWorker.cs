namespace DeadlockAnalyser.Core.Analysis;

public sealed record AnalysisWorker(string Worker, string Procedure, string Held, string Requested);
