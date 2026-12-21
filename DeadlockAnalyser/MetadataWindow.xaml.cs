using System.Windows;
using DeadlockAnalyser.Core;
using Microsoft.Data.SqlClient;

namespace DeadlockAnalyser;

public partial class MetadataWindow : Window
{
    private readonly CancellationTokenSource closing = new();
    private readonly ResourceLocator[] targets;

    public MetadataWindow(DeadlockGraph graph, Resource? selected, string server)
    {
        InitializeComponent();
        targets = graph.Resources.Select(r => ResourceLocator.From(graph, r)).ToArray();
        Server.Text = server;
        ResourcesList.ItemsSource = targets.Select((t, i) =>
            $"R{i + 1} · {t.Resource.Type} · {t.Resource.ObjectName ?? t.Resource.Id} · {t.Resource.IndexName}").ToArray();
        ResourcesList.SelectedIndex = Math.Max(0, Array.FindIndex(graph.Resources, r => ReferenceEquals(r, selected)));
        Closed += (_, _) => closing.Cancel();
    }

    private void ClearResult(object sender, RoutedEventArgs e) => ResultText?.Clear();

    private void SelectTarget(object sender, RoutedEventArgs e)
    {
        if (ResourcesList.SelectedIndex < 0) return;
        var target = targets[ResourcesList.SelectedIndex];
        Capture.Text = target.Summary;
        if (!NamesOnly.IsChecked.GetValueOrDefault()) Database.Text = target.Database ?? "";
        Resolve.IsEnabled = !target.Resource.IsExchange;
        ResultText.Text = target.Resource.IsExchange ? "Parallel exchange. No stored object or page to resolve." : "";
    }

    private async void Lookup(object sender, RoutedEventArgs e)
    {
        var target = targets[ResourcesList.SelectedIndex];
        ResourcesList.IsEnabled = Server.IsEnabled = Database.IsEnabled = NamesOnly.IsEnabled = Resolve.IsEnabled = false;
        ResultText.Text = "Reading current catalog…";
        try
        {
            ResultText.Text = await MetadataReader.ResolveAsync(Server.Text.Trim(), Database.Text.Trim(),
                target, NamesOnly.IsChecked == true, closing.Token);
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) when (ex is SqlException or InvalidOperationException or ArgumentException or TimeoutException)
        {
            ResultText.Text = $"Lookup unavailable. {ex.Message}";
        }
        finally
        {
            ResourcesList.IsEnabled = Server.IsEnabled = Database.IsEnabled = NamesOnly.IsEnabled = Resolve.IsEnabled = true;
        }
    }
}
