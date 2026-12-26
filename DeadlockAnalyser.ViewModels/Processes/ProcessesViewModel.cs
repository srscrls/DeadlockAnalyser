using DeadlockAnalyser.Core.Overview;

namespace DeadlockAnalyser.ViewModels.Processes;

public sealed class ProcessesViewModel(GraphDetails? graph)
{
    public ProcessDetails[] Workers { get; } = graph?.Processes ?? [];
    public bool ShowEcid => Workers.Any(p => p.Process.Ecid is not (null or "" or "0"));
    public ProcessDetails? InitialWorker => Workers.FirstOrDefault(p => p.IsVictim) ?? Workers.FirstOrDefault();
}
