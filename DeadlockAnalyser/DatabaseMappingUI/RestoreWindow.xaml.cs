using System.Data.Common;
using System.Windows.Controls;
using System.Windows;
using DeadlockAnalyser.Core.Interfaces;
using DeadlockAnalyser.Core.Models;
using DeadlockAnalyser.Core.Resources;

namespace DeadlockAnalyser.DatabaseMappingUI;

public partial class RestoreWindow : Window
{
    private readonly ResourceLocator[] resources;
    private readonly CancellationTokenSource closing = new();
    internal DatabaseMapping? Mapping { get; private set; }

    private readonly IDatabaseCatalog catalog;
    private readonly IDatabaseMappingValidator validator;

    internal RestoreWindow(IDatabaseCatalog catalog, IDatabaseMappingValidator validator, DeadlockGraph graph, string server, DatabaseMapping? current)
    {
        this.catalog = catalog;
        this.validator = validator;
        InitializeComponent();
        Closed += (_, _) => closing.Cancel();
        resources = graph.Resources.Where(r => !r.IsExchange).Select(r => ResourceLocator.From(graph, r)).ToArray();
        Server.ItemsSource = new[] { server, "lpc:localhost", "localhost", @"(localdb)\MSSQLLocalDB" }.Distinct().ToArray();
        Server.Text = server;
        Server.AddHandler(System.Windows.Controls.Primitives.TextBoxBase.TextChangedEvent,
            new TextChangedEventHandler((_, _) =>
            {
                if (Server.IsKeyboardFocusWithin)
                {
                    Destination.ItemsSource = null;
                    Destination.Text = "";
                    Status.Text = "";
                }
            }));
        Destination.Text = current?.Target ?? "";
        Destination.AddHandler(System.Windows.Controls.Primitives.TextBoxBase.TextChangedEvent,
            new TextChangedEventHandler((_, _) => { if (Destination.IsEnabled) Status.Text = ""; }));
        Destination.SelectionChanged += (_, _) => { if (Destination.IsEnabled) Status.Text = ""; };
        if (!DatabaseMapping.CanMap(resources))
        {
            Original.Text = "Mapping requires one captured database with an object or HoBT identifier.";
            ListButton.IsEnabled = ApplyButton.IsEnabled = false;
            return;
        }
        var source = resources.First(r => r.DatabaseId != null);
        Original.Text = $"{source.Database} (ID {source.DatabaseId})";
    }

    private async Task Run(Func<string, CancellationToken, Task> action)
    {
        var server = Server.Text.Trim();
        if (server.Length == 0) { Status.Text = "Enter a server."; return; }
        Server.IsEnabled = Destination.IsEnabled = ListButton.IsEnabled = ApplyButton.IsEnabled = false;
        Status.Text = "Checking SQL Server…";
        try { await action(server, closing.Token); }
        catch (OperationCanceledException) { }
        catch (Exception ex) when (ex is DbException or InvalidOperationException or ArgumentException or TimeoutException)
        {
            Status.Text = ex.Message;
        }
        finally { Server.IsEnabled = Destination.IsEnabled = ListButton.IsEnabled = ApplyButton.IsEnabled = true; }
    }

    private async void ListDatabases(object sender, RoutedEventArgs e) =>
        await Run(async (server, token) =>
        {
            var names = await catalog.ListAsync(server, token);
            Destination.ItemsSource = names;
            Status.Text = $"{names.Count} accessible databases. Select the restored copy.";
        });

    private async void Apply(object sender, RoutedEventArgs e) =>
        await Run(async (server, token) =>
        {
            var target = Destination.Text.Trim();
            Mapping = await validator.ValidateAsync(server, target, resources, token);
            DialogResult = true;
        });
}
