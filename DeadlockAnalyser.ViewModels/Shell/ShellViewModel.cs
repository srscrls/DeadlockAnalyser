using DeadlockAnalyser.Core.Comparison;
using DeadlockAnalyser.Core.Interfaces;
using DeadlockAnalyser.Core.Cycles;
using DeadlockAnalyser.Core.Overview;

namespace DeadlockAnalyser.ViewModels.Shell;

public sealed class ShellViewModel(IDeadlockFileReader files)
{
    public string Server { get; private set; } = "lpc:localhost";
    public bool AutoResolve { get; private set; }
    public string Status { get; private set; } = "";
    public string Notes { get; private set; } = "";
    public GraphRow[] Rows { get; private set; } = [];
    public PatternGroup[] Groups { get; private set; } = [];
    public GraphRow? Selected { get; private set; }
    public GraphDetails? Details { get; private set; }
    public CycleList Cycles { get; private set; } = new([], false);

    public async Task ImportFilesAsync(string[] paths, CancellationToken token)
    {
        var result = await files.ReadAsync(paths, token);
        token.ThrowIfCancellationRequested();
        Load(result, "lpc:localhost", false);
    }

    public void Load(DeadlockImportResult result, string server, bool autoResolve)
    {
        var (batch, notes) = result;
        Server = server;
        AutoResolve = autoResolve;
        Groups = batch.Groups;
        Rows = batch.Graphs.Select(s => new GraphRow(s.Number, s.Graph) { Source = s.Sources[0] }).ToArray();
        Select(Rows.FirstOrDefault());
        var message = $"{batch.Imported} imported  ·  {batch.Graphs.Length} distinct  ·  {batch.Imported - batch.Graphs.Length} duplicates  ·  {batch.Groups.Length - 1} recurring patterns";
        Status = message + (notes.Count == 0 ? "" : $"   |   {notes[0]}" + (notes.Count > 1 ? $" (+{notes.Count - 1} more, hover for details)" : ""));
        Notes = string.Join("\n", notes);
    }

    public void Select(GraphRow? row)
    {
        if (ReferenceEquals(row, Selected)) return;
        Selected = row;
        Details = row == null ? null : new GraphDetails(row.Graph);
        Cycles = Details == null ? new([], false) : CycleList.Build(Details);
    }
}
