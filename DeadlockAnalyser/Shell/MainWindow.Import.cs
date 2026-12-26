using System.Windows;
using DeadlockAnalyser.Core.Comparison;

namespace DeadlockAnalyser.Shell;

public partial class MainWindow
{
    private async void OpenFile(object sender, RoutedEventArgs e)
    {
        var paths = picker.ChooseDeadlocks(this);
        if (paths.Length > 0) await ImportFiles(paths);
    }

    public async Task ImportFiles(string[] paths)
    {
        OpenButton.IsEnabled = SqlButton.IsEnabled = false;
        Status.Text = $"Reading {paths.Length} file(s)…";
        try
        {
            var result = await files.ReadAsync(paths, CancellationToken.None);
            autoResolveResources = false;
            inspectionServer = "lpc:localhost";
            DisplayBatch(result.Batch, result.Notes);
        }
        finally { OpenButton.IsEnabled = SqlButton.IsEnabled = true; }
    }

    private void OpenEvents(object sender, RoutedEventArgs e)
    {
        if (dialogs.ImportEvents(this) is not { } import) return;
        autoResolveResources = import.AutoResolve;
        inspectionServer = import.Server;
        DisplayBatch(import.Result.Batch, import.Result.Notes);
    }

    private void DisplayBatch(ComparisonBatch batch, List<string> notes)
    {
        var message = $"{batch.Imported} imported  ·  {batch.Graphs.Length} distinct  ·  {batch.Imported - batch.Graphs.Length} duplicates  ·  {batch.Groups.Length - 1} recurring patterns";
        Status.Text = message + (notes.Count == 0 ? "" : $"   |   {notes[0]}" + (notes.Count > 1 ? $" (+{notes.Count - 1} more, hover for details)" : ""));
        Status.ToolTip = string.Join("\n", notes);
        Overview.BeginImport();
        Summary.ItemsSource = batch.Graphs.Select(s => new GraphRow(s.Number, s.Graph) { Source = s.Sources[0] }).ToArray();
        Summary.SelectedIndex = batch.Graphs.Length == 0 ? -1 : 0;
        Patterns.ItemsSource = batch.Groups;
        Patterns.SelectedIndex = 0;
        Views.SelectedItem = OverviewTab;
    }
}
