using DeadlockAnalyser.Core.Cycles;
using DeadlockAnalyser.Core.DeadlockWalkthrough;
using DeadlockAnalyser.Core.Overview;
using DeadlockAnalyser.Core.Resources.Keys;

namespace DeadlockAnalyser.ViewModels.Overview;

public sealed class OverviewViewModel(GraphDetails? graph, CycleList paths)
{
    public bool UseModal { get; } = graph != null && paths.Paths.Count > 0 && WalkthroughSequence.SupportsModal(graph);
    public string[] Choices { get; } = ["All workers", .. paths.Paths.Select((path, i) => $"Cycle {i + 1} · {path.Length} workers")];
    public int InitialIndex => paths.Paths.Count == 1 && !paths.Truncated ? 1 : 0;
    public bool CanSort { get; private set; }
    public LockRow[] Rows { get; private set; } = [];
    public WalkthroughStep[] Steps { get; private set; } = [];
    public string Headline { get; private set; } = "";

    public void Select(int pickerIndex, IReadOnlyDictionary<int, KeyCandidate> keys)
    {
        var path = paths.Paths.ElementAtOrDefault(pickerIndex - 1);
        CanSort = path == null;
        Rows = graph == null ? [] : LockRow.Build(graph, path, keys);
        Steps = path == null ? [] : WalkthroughStep.Build(Rows);
        string prefix = Rows.Any(r => r.Worker.IsVictim) ? "" : "No victim shown · ";
        Headline = graph == null ? "Open a deadlock to see who is waiting for whom." :
            path == null ? $"{prefix}{Rows.Length} workers     |     {paths.Paths.Count}{(paths.Truncated ? "+" : "")} {(paths.Paths.Count == 1 ? "cycle" : "cycles")}"
            : $"{prefix}Follow the rows down and back to the first worker";
    }
}
