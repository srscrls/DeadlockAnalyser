using DeadlockAnalyser.Core.Comparison;
using DeadlockAnalyser.Core.Interfaces;
using DeadlockAnalyser.Core.Cycles;
using DeadlockAnalyser.Core.Overview;

namespace DeadlockAnalyser.ViewModels.Shell;

public sealed class ShellViewModel(IDeadlockFileReader files, IDeadlockXmlReader xmlReader)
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

    public async Task ImportXmlAsync(string text, CancellationToken token)
    {
        var result = await Task.Run(() =>
        {
            var xml = text.Trim().TrimStart('\uFEFF').TrimStart();
            // Clipboard text is already decoded, regardless of the original byte encoding.
            if (xml.StartsWith("<?xml", StringComparison.Ordinal) && xml.Length > 5 &&
                char.IsWhiteSpace(xml[5]) && xml.IndexOf("?>", StringComparison.Ordinal) is int end && end >= 0)
                xml = xml[(end + 2)..];
            using var stream = new System.IO.MemoryStream(System.Text.Encoding.UTF8.GetBytes(xml));
            var graphs = xmlReader.Read(stream, out var repaired, token);
            var batch = ComparisonBatch.Build(graphs.Select((g, i) => ($"Clipboard graph {i + 1}", g)), token);
            return new DeadlockImportResult(batch, repaired ? ["Closing tag repaired in memory"] : []);
        }, token);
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
