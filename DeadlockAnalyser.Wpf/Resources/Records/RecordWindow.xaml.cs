using DeadlockAnalyser.ViewModels.Shared;
using System.Data.Common;
using System.Windows;
using DeadlockAnalyser.Core.Interfaces;
using DeadlockAnalyser.Core.Models;
using DeadlockAnalyser.Core.Resources.Keys;
using DeadlockAnalyser.Core.Resources;

namespace DeadlockAnalyser.Resources.Records;

public partial class RecordWindow : Window
{
    internal KeyCandidate? ResolvedKey { get; private set; }
    private readonly AsyncOperation lookup = new();

    internal RecordWindow(IKeyRecordReader reader, string server, DeadlockGraph graph, Resource resource, int number, KeyCandidate? expectedKey, DatabaseMapping? mapping = null)
    {
        InitializeComponent();
        var target = ResourceLocator.From(graph, resource);
        if (mapping != null) Title = $"Restored record · {mapping.Target} · {server}";
        Heading.Text = $"R{number} · {resource.ObjectName ?? resource.Id ?? resource.Type}";
        Identity.Text = expectedKey == null ? server : $"{server} · {expectedKey.Value}";
        Status.Text = "Checking the current key and reading the record…";
        Closed += (_, _) => lookup.Discard();
        ContentRendered += async (_, _) =>
        {
            using var operation = lookup.Start();
            try
            {
                var result = await reader.ReadAsync(server, target.Database ?? "", graph, target, true, operation.Token, mapping);
                if (!operation.CanPublish) return;
                if (result.Key == null) Status.Text = result.Report;
                else if (expectedKey != null && result.Key != expectedKey)
                    Status.Text = "The key has changed. Close this window and resolve the keys again.";
                else
                {
                    ResolvedKey = result.Key;
                    Identity.Text = $"{server} · {result.Key.Value}";
                    Status.Text = result.Key.Note is { } note
                        ? $"{note} · One current row matched. Data may have changed since the deadlock."
                        : resource.Type == "ridlock"
                        ? $"{result.Columns.Count} columns · Current heap row. The original row may have moved or the slot may have been reused."
                        : $"{result.Columns.Count} columns · Current SQL Server values may differ from the deadlock snapshot.";
                    Fields.ItemsSource = result.Columns;
                }
            }
            catch (OperationCanceledException) { }
            catch (Exception ex) when (ex is DbException or InvalidOperationException or ArgumentException or TimeoutException or NotSupportedException)
            {
                if (operation.CanPublish) Status.Text = $"Record unavailable. {ex.Message}";
            }
        };
    }
}
