using System.ComponentModel;
using DeadlockAnalyser.Core.Caching;
using DeadlockAnalyser.Core.Inspection;
using DeadlockAnalyser.Core.Interfaces;
using DeadlockAnalyser.Core.Overview;
using DeadlockAnalyser.Core.Sources;
using DeadlockAnalyser.ViewModels.Sources;

namespace DeadlockAnalyser.ViewModels.Inspection;

public sealed class SqlInspectorViewModel : INotifyPropertyChanged, IDisposable
{
    private readonly InspectionService inspections;
    private readonly LockEntry[] locks;
    private StackInspection? stack;
    public LockRow Row { get; }
    public ResolutionCache Cache { get; }
    public string Server { get; }
    public string Heading => $"{Row.Session}   ·   SQL and lock inspection";
    public InspectionFrameViewModel[] Frames { get; }
    public int SelectedIndex { get; private set; }
    public InspectionFrameViewModel Selected => Frames[SelectedIndex];
    public LockReasonViewModel[] Reasons { get; private set; } = [];
    public string Advice { get; private set; } = "";
    public bool SourceChanged { get; private set; }
    public bool CanLoadSource { get; private set; }
    public IReadOnlyDictionary<SqlDependency, (int Depth, SqlSource? Source)>? DependencyOptions =>
        stack?.DependencyOptions;
    public event PropertyChangedEventHandler? PropertyChanged;

    public SqlInspectorViewModel(ISqlDependencyReader dependencies, LockRow row, string server,
        int? procedureFrame = null, ResolutionCache? cache = null)
    {
        Row = row;
        Cache = cache ?? new();
        Server = server;
        inspections = new(dependencies, Cache, server);
        locks = [.. row.Held, .. row.Requested];
        Frames = FrameSources.Frames(row.Worker).Select((frame, i) =>
            new InspectionFrameViewModel(row.Worker, frame, i)).ToArray();
        Select(procedureFrame is int index && index >= 0 && index < Frames.Length ? index : 0);
    }

    public void Select(int index, bool expand = true)
    {
        if ((uint)index >= Frames.Length) return;
        if (SelectedIndex != index) Selected.IsSelected = false;
        SelectedIndex = index;
        Selected.IsSelected = true;
        if (expand) Selected.IsExpanded = true;
        PropertyChanged?.Invoke(this, new(nameof(SelectedIndex)));
        PropertyChanged?.Invoke(this, new(nameof(Selected)));
    }

    public void ExpandAll(bool expand)
    {
        foreach (var frame in Frames) frame.IsExpanded = expand;
    }

    public async Task RefreshAsync(bool sourceChanged = false)
    {
        if (sourceChanged)
        {
            SourceChanged = true;
            inspections.Invalidate(Row);
            Selected.IsExpanded = true;
        }
        CanLoadSource = false;
        PropertyChanged?.Invoke(this, new(nameof(CanLoadSource)));
        try
        {
            var results = await inspections.InspectAsync(Row);
            if (results == null) return;
            var result = results[0];
            stack = result.Stack;
            foreach (var frame in Frames) frame.Update(result);
            Reasons = locks.Select(entry => new LockReasonViewModel(entry, locks, stack, Row.Worker)).ToArray();
            Advice = LockExplanation.Advice(Row);
        }
        catch (Exception ex)
        {
            stack = null;
            foreach (var frame in Frames) frame.Update(null);
            Reasons = [];
            Advice = $"Unable to inspect SQL. {ex.Message}";
        }
        CanLoadSource = true;
        PropertyChanged?.Invoke(this, new(null));
    }

    public void Dispose() => inspections.Dispose();
}
