using DeadlockAnalyser.Core.Models;

namespace DeadlockAnalyser.ViewModels.Shell;

public record GraphRow(int Number, DeadlockGraph Graph)
{
    public string Source { get; init; } = "";
    public string Label => $"#{Number}   {Source}    |    Processes: {Processes}    |    Resources: {Resources}    |    Exchanges: {Graph.Resources.Count(r => r.IsExchange)}    |    Victims: {Victims}";
    public int Processes => Graph.Processes.Length;
    public int Resources => Graph.Resources.Length;
    public string Victims => Graph.Victims.Length == 0 ? "Unspecified" : string.Join(", ", Graph.Victims);
}
