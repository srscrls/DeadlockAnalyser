using System.Windows;
using DeadlockAnalyser.Core;
using Microsoft.Data.SqlClient;

namespace DeadlockAnalyser;

public partial class MetadataWindow : Window
{
    private readonly CancellationTokenSource closing = new();
    private readonly DeadlockGraph graph;
    private readonly ResourceLocator[] targets;

    public MetadataWindow(DeadlockGraph graph, Resource? selected, string server)
    {
        InitializeComponent();
        this.graph = graph;
        targets = graph.Resources.Select(r => ResourceLocator.From(graph, r)).ToArray();
        Server.Text = server;
        ResourcesList.ItemsSource = targets.Select((t, i) =>
            $"R{i + 1} · {t.Resource.Type} · {t.Resource.ObjectName ?? t.Resource.Id} · {t.Resource.IndexName}").ToArray();
        ResourcesList.SelectedIndex = Math.Max(0, Array.FindIndex(graph.Resources, r => ReferenceEquals(r, selected)));
        Closed += (_, _) => closing.Cancel();
    }

    private void ClearResult(object sender, RoutedEventArgs e)
    {
        ResultText?.Clear();
        if (ResourcesList.SelectedIndex < 0) return;
        var target = targets[ResourcesList.SelectedIndex];
        var hash = KeyLock.Hash(graph, target);
        KeyPanel.Visibility = target.Resource.Type == "keylock" ? Visibility.Visible : Visibility.Collapsed;
        FindRecord.IsEnabled = hash != null && NamesOnly.IsChecked != true &&
            string.Equals(Database.Text.Trim(), target.Database, StringComparison.OrdinalIgnoreCase);
        KeyHint.Text = hash == null ? "No unambiguous waiter key hash in the report." :
            $"KEY ({hash}) · Original database only. May scan a unique clustered index (up to 100,000 estimated rows).";
    }

    private void SelectTarget(object sender, RoutedEventArgs e)
    {
        if (ResourcesList.SelectedIndex < 0) return;
        var target = targets[ResourcesList.SelectedIndex];
        FullRow.IsChecked = false;
        Capture.Text = target.Summary;
        if (!NamesOnly.IsChecked.GetValueOrDefault()) Database.Text = target.Database ?? "";
        Resolve.IsEnabled = !target.Resource.IsExchange;
        ClearResult(sender, e);
        ResultText.Text = target.Resource.IsExchange ? "Parallel exchange. No stored object or page to resolve." : "";
    }

    private async void Lookup(object sender, RoutedEventArgs e)
    {
        var target = targets[ResourcesList.SelectedIndex];
        ResourcesList.IsEnabled = Server.IsEnabled = Database.IsEnabled = NamesOnly.IsEnabled = Resolve.IsEnabled = false;
        KeyPanel.IsEnabled = false;
        bool record = sender == FindRecord;
        ResultText.Text = record ? "Checking index and matching the current key…" : "Reading current catalog…";
        try
        {
            ResultText.Text = record
                ? await KeyRecordReader.FindAsync(Server.Text.Trim(), Database.Text.Trim(), graph, target, FullRow.IsChecked == true, closing.Token)
                : await MetadataReader.ResolveAsync(Server.Text.Trim(), Database.Text.Trim(),
                target, NamesOnly.IsChecked == true, closing.Token);
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) when (ex is SqlException or InvalidOperationException or ArgumentException or TimeoutException)
        {
            ResultText.Text = $"Lookup unavailable. {ex.Message}";
        }
        finally
        {
            KeyPanel.IsEnabled = true;
            ResourcesList.IsEnabled = Server.IsEnabled = Database.IsEnabled = NamesOnly.IsEnabled = Resolve.IsEnabled = true;
        }
    }
}
