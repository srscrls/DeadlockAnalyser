using System.Windows;
using DeadlockAnalyser.Core;
using Microsoft.Data.SqlClient;

namespace DeadlockAnalyser;

public partial class RecordWindow : Window
{
    private readonly CancellationTokenSource closing = new();

    public RecordWindow(string server, DeadlockGraph graph, LockEntry entry)
    {
        InitializeComponent();
        var target = ResourceLocator.From(graph, entry.Resource.Resource);
        Heading.Text = $"{entry.Reference} · {entry.Name}";
        Identity.Text = $"{server} · {entry.KeyValue}";
        Status.Text = "Checking the current key and reading the record…";
        Closed += (_, _) => closing.Cancel();
        ContentRendered += async (_, _) =>
        {
            try
            {
                var result = await KeyRecordReader.ReadAsync(server, target.Database ?? "", graph, target, true, closing.Token);
                if (closing.IsCancellationRequested) return;
                if (result.Key == null) Status.Text = result.Report;
                else if (result.Key != entry.KeyValue)
                    Status.Text = "The key has changed. Close this window and resolve the keys again.";
                else
                {
                    Status.Text = $"{result.Columns.Count} columns · Current SQL Server values may differ from the deadlock snapshot.";
                    Fields.ItemsSource = result.Columns;
                }
            }
            catch (OperationCanceledException) { }
            catch (Exception ex) when (ex is SqlException or InvalidOperationException or ArgumentException or TimeoutException or NotSupportedException)
            {
                Status.Text = $"Record unavailable. {ex.Message}";
            }
        };
    }
}
