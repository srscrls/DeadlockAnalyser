using DeadlockAnalyser.Core.Analysis;
using DeadlockAnalyser.Core.Cycles;
using DeadlockAnalyser.Core.Resources.Keys;

namespace DeadlockAnalyser.ViewModels.Analysis;

public sealed class AnalysisViewModel(CycleList cycles)
{
    private IReadOnlyDictionary<int, KeyCandidate> keys = new Dictionary<int, KeyCandidate>();
    public bool HasCycles => cycles.Paths.Count > 0;
    public string Note => cycles.Truncated ? "Cycle search limit reached. Results are partial."
        : !HasCycles ? "No resolved cycle available for analysis." : "";
    public string[] Labels { get; } = cycles.Paths.Select((path, index) =>
    {
        int exchanges = path.Count(step => step.Resource.Resource.IsExchange);
        string kind = exchanges == 0 ? "Locks" : exchanges == path.Length ? "Exchanges" : "Mixed";
        string victim = path.Any(step => step.Waiter.Participant!.IsVictim) ? " · victim" : "";
        return $"Cycle {index + 1} · {path.Length} workers · {kind}{victim}";
    }).ToArray();

    public void UpdateKeys(IReadOnlyDictionary<int, KeyCandidate> values) => keys = values;

    public PatternReport? ReportFor(int index) =>
        cycles.Paths.ElementAtOrDefault(index) is { } path ? PatternReport.Build(path, keys) : null;
}
