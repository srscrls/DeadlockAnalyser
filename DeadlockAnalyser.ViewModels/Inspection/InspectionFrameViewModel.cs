using System.ComponentModel;
using DeadlockAnalyser.Core.Inspection;
using DeadlockAnalyser.Core.Models;
using DeadlockAnalyser.Core.Overview;
using DeadlockAnalyser.Core.Sources;
using DeadlockAnalyser.ViewModels.Sources;

namespace DeadlockAnalyser.ViewModels.Inspection;

public sealed class InspectionFrameViewModel(ProcessDetails worker, Frame frame, int index) : INotifyPropertyChanged
{
    public int Index => index;
    public string Label { get; } = $"Frame {index + 1} · {FrameSources.Name(worker, index)}";
    public string Header { get; private set; } = "";
    public string Status => Sql == null ? "" : $"{Source.Kind} · {Sql.Status}";
    public SqlSource Source { get; private set; } = SqlSource.Captured;
    public SqlInspection? Sql { get; private set; }
    public bool ShowNumbers => Source.Definition != null || Sql is { Acquisitions.Count: > 0 } or { Scopes.Count: > 0 };
    public LockEntry[] Requests { get; private set; } = [];
    public FrameLockSummary[] Summaries { get; private set; } = [];
    public event PropertyChangedEventHandler? PropertyChanged;

    public bool IsSelected
    {
        get;
        internal set { field = value; PropertyChanged?.Invoke(this, new(nameof(IsSelected))); }
    }

    public bool IsExpanded
    {
        get;
        set { field = value; PropertyChanged?.Invoke(this, new(nameof(IsExpanded))); }
    }

    internal void Update(InspectionResult? result)
    {
        Source = result?.Sources[index] ?? SqlSource.Captured;
        Sql = result?.Stack.Sources[index];
        Header = Label;
        Summaries = [];
        Requests = [];
        if (result != null && Sql != null)
        {
            bool input = index == worker.Process.Frames.Length;
            if (input && index > 0 && Source.Definition == null) Sql = Sql with { Start = -1, End = -1 };
            if (!input) Header += $" · line {frame.Line ?? "?"}";
            if (!input && index == 0) Header += " · Executing";
            if (!input && index > 0 && Sql.Operation == "EXEC") Header += $" · Calls frame {index}";
            var flags = new List<string>();
            if (Sql.Scopes.Count > 0 || Sql.InheritedTransaction != null) flags.Add("Transaction scope");
            if (Sql.Acquisitions.Count > 0) flags.Add("Likely acquisition");
            if (flags.Count > 0) Header += "\n" + string.Join(" · ", flags);
            var mapped = result.Stack.Matches.Where(m => m.Value.FrameIndex == index).ToArray();
            Requests = mapped.Where(m => m.Key.Pending).Select(m => m.Key).ToArray();
            Summaries = mapped.Select(m => new FrameLockSummary(
                $"{m.Value.Operation} · {m.Key.InspectionTitle}", m.Key.Pending)).ToArray();
        }
        PropertyChanged?.Invoke(this, new(null));
    }
}
