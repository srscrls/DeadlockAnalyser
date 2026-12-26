using System.Data.Common;
using System.Windows;
using DeadlockAnalyser.Core.Comparison;
using DeadlockAnalyser.Core.Interfaces;

namespace DeadlockAnalyser.ExtendedEvents;

public partial class EventWindow : Window
{
    private readonly CancellationTokenSource cancellation = new();
    public string SelectedServer { get; private set; } = "";
    public bool AutoResolveResources => AutoResolve.IsChecked == true;
    public DeadlockImportResult? Result { get; private set; }

    private readonly IExtendedEventsReader reader;

    public EventWindow(IExtendedEventsReader reader)
    {
        this.reader = reader;
        InitializeComponent();
        Closed += (_, _) => cancellation.Cancel();
    }

    private async void Import(object sender, RoutedEventArgs e)
    {
        var server = Local.IsChecked == true ? "lpc:localhost" : Server.Text.Trim();
        bool ring = SourceChoice.SelectedIndex == 1;
        if (!int.TryParse(Days.Text, out var days) || !int.TryParse(Limit.Text, out var limit))
        {
            Notice.Text = "Enter whole numbers for days and event limit.";
            return;
        }
        AutoResolve.IsEnabled = ReadEvents.IsEnabled = false;
        Notice.Text = "Reading system_health…";
        try
        {
            var token = cancellation.Token;
            var data = await Task.Run(() => reader.ReadAsync(server, ring, days, limit, token), token);
            if (token.IsCancellationRequested) return;
            if (data.Batch.Imported == 0)
            {
                Notice.Text = "No usable deadlock reports in this range. " + string.Join(" ", data.Notes);
                return;
            }
            SelectedServer = server;
            Result = data;
            DialogResult = true;
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) when (ex is DbException or ArgumentException or InvalidOperationException or TimeoutException)
        {
            Notice.Text = ex.Message;
        }
        finally { ReadEvents.IsEnabled = true; }
    }
}
