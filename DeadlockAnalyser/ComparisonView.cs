using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Xml;
using DeadlockAnalyser.Core;
using DeadlockAnalyser.Parsing;
using Microsoft.Win32;

namespace DeadlockAnalyser;

public partial class MainWindow
{
    private async void OpenFile(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog { Multiselect = true, Filter = "SQL Server deadlock files|*.xdl;*.xml" };
        if (dialog.ShowDialog(this) == true) await ImportFiles(dialog.FileNames);
    }

    public async Task ImportFiles(string[] paths)
    {
        OpenButton.IsEnabled = SqlButton.IsEnabled = false;
        Status.Text = $"Reading {paths.Length} file(s)…";
        try
        {
            var notes = new List<string>();
            var batch = await Task.Run(() =>
            {
                var input = new List<(string, DeadlockGraph)>();
                foreach (var path in paths)
                {
                    var name = Path.GetFileName(path);
                    try
                    {
                        using var file = File.OpenRead(path);
                        var graphs = DeadlockReader.Read(file, out var repaired);
                        if (repaired) notes.Add($"{name} – closing tag repaired in memory");
                        input.AddRange(graphs.Select((g, i) => ($"{name} · graph {i + 1}", g)));
                    }
                    catch (Exception ex) when (ex is IOException or InvalidDataException or XmlException or UnauthorizedAccessException)
                    {
                        notes.Add($"{name} – skipped. {ex.Message}");
                    }
                }
                return ComparisonBatch.Build(input);
            });

            autoResolveResources = false;
            inspectionServer = "lpc:localhost";
            DisplayBatch(batch, notes);
        }
        finally { OpenButton.IsEnabled = SqlButton.IsEnabled = true; }
    }

    private void OpenEvents(object sender, RoutedEventArgs e)
    {
        var window = new EventWindow { Owner = this };
        if (window.ShowDialog() == true && window.Result is { } result)
        {
            autoResolveResources = window.AutoResolveResources;
            inspectionServer = window.SelectedServer;
            DisplayBatch(result.Batch, result.Notes);
        }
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

    private void SelectPattern(object sender, SelectionChangedEventArgs e)
    {
        var group = Patterns.SelectedItem as PatternGroup;
        var matches = group?.Matches ?? [];
        LeftGraph.ItemsSource = RightGraph.ItemsSource = matches;
        LeftGraph.SelectedIndex = matches.Length > 0 ? 0 : -1;
        RightGraph.SelectedIndex = matches.Length > 1 ? 1 : -1;
        PatternText.Text = group?.Value ?? "";
    }

    private void CompareGraphs(object sender, SelectionChangedEventArgs e)
    {
        var left = LeftGraph.SelectedItem as Snapshot;
        var right = RightGraph.SelectedItem as Snapshot;
        InspectLeft.IsEnabled = left != null;
        InspectRight.IsEnabled = right != null;
        Difference.ItemsSource = left != null && right != null ? ComparisonBatch.Compare(left, right).ToArray() : null;
        CompareHint.Text = left == null ? "Open XML or XDL files to compare graphs." :
            right == null ? "Select at least two distinct graphs when opening files." :
            left == right ? "Both selections refer to the same graph." : "Select a pattern to limit both lists to matching graphs.";
    }

    private void InspectMatch(object sender, RoutedEventArgs e)
    {
        if ((sender == InspectLeft ? LeftGraph : RightGraph).SelectedItem is not Snapshot graph) return;
        Summary.SelectedIndex = graph.Number - 1;
        Views.SelectedItem = OverviewTab;
    }
}
