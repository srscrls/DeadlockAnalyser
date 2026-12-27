using System.ComponentModel;
using DeadlockAnalyser.Core.Caching;
using DeadlockAnalyser.Core.Cycles;
using DeadlockAnalyser.Core.DeadlockWalkthrough;
using DeadlockAnalyser.Core.Inspection;
using DeadlockAnalyser.Core.Interfaces;
using DeadlockAnalyser.Core.Overview;
using DeadlockAnalyser.Core.Resources.Keys;
using DeadlockAnalyser.Core.Sources;
using DeadlockAnalyser.Core.Sql;
using DeadlockAnalyser.ViewModels.Inspection;

namespace DeadlockAnalyser.ViewModels.DeadlockWalkthrough;

public sealed class WalkthroughViewModel(ISqlDependencyReader dependencies, GraphDetails graph, CycleList cycles,
    IReadOnlyDictionary<int, KeyCandidate> keys, string server, ResolutionCache cache) : INotifyPropertyChanged, IDisposable
{
    private readonly InspectionService inspections = new(dependencies, cache, server);
    private LockRow[] rows = [];
    private WalkthroughSequence? sequence;
    public string[] Cycles { get; } = cycles.Paths.Select((p, i) => $"Cycle {i + 1} · {p.Length} workers").ToArray();
    public WalkthroughProgressViewModel[] Progress { get; private set; } = [];
    public WalkthroughPaneViewModel? Left { get; private set; }
    public WalkthroughPaneViewModel? Right { get; private set; }
    public bool ToRight => Left?.Wait != null;
    public bool ToLeft => rows.Length == 2 && Right?.Wait != null;
    public bool SourceChanged { get; private set; }
    public int Position { get; private set; }
    public bool CanRestart => Position > 0;
    public bool CanShowComplete => sequence != null && Position < sequence.Outcome;
    public bool ShowVictim => sequence?.Outcome == Position && rows.Any(r => r.Worker.IsVictim);
    public string NextLabel => CanShowComplete ? "Next →" : "Replay";
    public string Counter => $"Step {Position + 1} of {Progress.Length}";
    public string Heading { get; private set; } = "";
    public string Detail { get; private set; } = "";
    public string Subtitle { get; private set; } = "";
    public string Confidence { get; private set; } = "";
    public event PropertyChangedEventHandler? PropertyChanged;

    public Task SelectCycleAsync(int index)
    {
        if ((uint)index >= Cycles.Length) return Task.CompletedTask;
        inspections.Reset();
        rows = LockRow.Build(graph, cycles.Paths[index], keys);
        sequence = new(rows);
        Subtitle = $"{rows[0].Worker.Database ?? "SQL Server"}   /   Reconstructed sequence" +
            (rows.Length > 2 ? " · Showing the active worker and its blocker" : "");
        return MoveAsync(0);
    }

    public Task NextAsync() => MoveAsync(CanShowComplete ? Position + 1 : 0);
    public Task PreviousAsync() => MoveAsync(Position - 1);
    public Task CompleteAsync() => MoveAsync(sequence?.Outcome ?? 0);
    public Task RestartAsync() => MoveAsync(0);

    public Task RefreshSourceAsync(WalkthroughPaneViewModel pane)
    {
        if (pane != Left && pane != Right) return Task.CompletedTask;
        SourceChanged = true;
        inspections.Invalidate(pane.Row);
        // The inspector can edit several frames before returning to the walkthrough.
        for (int index = 0; index < pane.Row.Worker.Process.Frames.Length; index++)
            ShareProcedure(pane, index);
        return MoveAsync(Position, true);
    }

    private void ShareProcedure(WalkthroughPaneViewModel pane, int index)
    {
        var worker = pane.Row.Worker;
        var frame = worker.Process.Frames[index];
        if (!ProcedureAddress.Named(frame)) return;
        var source = cache.SelectedSource(worker.Process, index);
        if (source == null || source == pane.Inspection.Sources[index]) return;
        var address = ProcedureAddress.Address(worker, frame);
        if (address.Database.Length == 0) return;
        var definition = ProcedureAddress.DefinesProcedure(source, address.Schema, address.Name) ? source : null;
        foreach (var row in rows)
        {
            var process = row.Worker.Process;
            for (int i = 0; i < process.Frames.Length; i++)
            {
                var other = process.Frames[i];
                if (SqlObjectNameMatcher.SameObject(frame.Procedure, other.Procedure) &&
                    ProcedureAddress.Address(row.Worker, other) == address && cache.ShareSource(process, i, definition))
                    inspections.Invalidate(row);
            }
        }
    }

    public async Task MoveAsync(int index, bool preserveFrames = false)
    {
        if (sequence == null || (uint)index >= sequence.Count) return;
        var (left, right) = sequence.Pair(index);
        var previousLeft = preserveFrames ? Left : null;
        var previousRight = preserveFrames ? Right : null;
        Left = Right = null;
        Position = index;
        (Heading, Detail) = sequence.Explain(index);
        Progress = Enumerable.Range(0, sequence.Count).Select(i => new WalkthroughProgressViewModel(
            i, sequence.Label(i), i == index, i > index, i == sequence.Outcome,
            i < sequence.Outcome && sequence.Steps[i].Entry.Pending)).ToArray();
        Confidence = "Matching SQL…";
        PropertyChanged?.Invoke(this, new(null));
        try
        {
            var results = await inspections.InspectAsync(rows[left], rows[right]);
            if (results == null) return;
            var sources = results.SelectMany(r => r.Stack.Sources).ToArray();
            Confidence = sources.Any(s => s.Match == StatementMatch.Unverified) ? "Some SQL unverified" :
                sources.Any(s => s.Match == StatementMatch.Partial) ? "Partial SQL matches" : "Reconstructed from report";
            WalkthroughPaneViewModel Pane(int i, InspectionResult result, WalkthroughPaneViewModel? previous) =>
                new(rows[i], result, sequence.Owner(i, index), sequence.Wait(i, index), sequence.IsVictim(i, index),
                    rows[sequence.Blocker(i)].Session, previous);
            Left = Pane(left, results[0], previousLeft);
            Right = Pane(right, results[1], previousRight);
        }
        catch (Exception ex)
        {
            Left = Right = null;
            Confidence = $"Unable to inspect SQL. {ex.Message}";
        }
        PropertyChanged?.Invoke(this, new(null));
    }

    public void Dispose() => inspections.Dispose();
}
