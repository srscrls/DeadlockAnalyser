using DeadlockAnalyser.Core;
using Microsoft.Data.SqlClient;
using System.Data;
using System.Windows;
using System.Windows.Controls;

namespace DeadlockAnalyser;

public partial class RestoreWindow : Window
{
    private readonly ResourceLocator[] resources;
    private readonly CancellationTokenSource closing = new();
    internal DatabaseMapping? Mapping { get; private set; }

    internal RestoreWindow(DeadlockGraph graph, string server, DatabaseMapping? current)
    {
        InitializeComponent();
        Closed += (_, _) => closing.Cancel();
        resources = graph.Resources.Where(r => !r.IsExchange).Select(r => ResourceLocator.From(graph, r)).ToArray();
        var sources = resources.Where(r => r.DatabaseId != null).Select(r => (r.Database, r.DatabaseId)).Distinct().ToArray();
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
        if (sources.Length != 1 || string.IsNullOrWhiteSpace(sources[0].Database) ||
            !resources.Any(r => r.DatabaseId != null && (r.HobtId != null || r.ObjectId != null)))
        {
            Original.Text = "Mapping requires one captured database with an object or HoBT identifier.";
            ListButton.IsEnabled = ApplyButton.IsEnabled = false;
            return;
        }
        Original.Text = $"{sources[0].Database} (ID {sources[0].DatabaseId})";
    }

    private async Task Run(Func<string, CancellationToken, Task> action)
    {
        var server = Server.Text.Trim();
        if (server.Length == 0) { Status.Text = "Enter a server."; return; }
        Server.IsEnabled = Destination.IsEnabled = ListButton.IsEnabled = ApplyButton.IsEnabled = false;
        Status.Text = "Checking SQL Server…";
        try { await action(server, closing.Token); }
        catch (OperationCanceledException) { }
        catch (Exception ex) when (ex is SqlException or InvalidOperationException or ArgumentException or TimeoutException)
        {
            Status.Text = ex.Message;
        }
        finally { Server.IsEnabled = Destination.IsEnabled = ListButton.IsEnabled = ApplyButton.IsEnabled = true; }
    }

    private async void ListDatabases(object sender, RoutedEventArgs e) =>
        await Run(async (server, token) =>
        {
            await using var connection = ProcedureReader.Connect(server, "master");
            await connection.OpenAsync(token);
            using var cmd = connection.CreateCommand();
            cmd.CommandText = "SELECT name FROM sys.databases WHERE database_id>4 AND state=0 AND HAS_DBACCESS(name)=1 ORDER BY name";
            var names = new List<string>();
            await using var reader = await cmd.ExecuteReaderAsync(token);
            while (await reader.ReadAsync(token)) names.Add(reader.GetString(0));
            Destination.ItemsSource = names;
            Status.Text = $"{names.Count} accessible databases. Select the restored copy.";
        });

    private async void Apply(object sender, RoutedEventArgs e) =>
        await Run(async (server, token) =>
        {
            var target = Destination.Text.Trim();
            if (target.Length is 0 or > 128) throw new ArgumentException("Choose a restored database.");
            await using var connection = ProcedureReader.Connect(server, target);
            await connection.OpenAsync(token);
            using var cmd = connection.CreateCommand();
            cmd.CommandTimeout = 10;
            cmd.CommandText = "SELECT DB_ID()";
            int id = Convert.ToInt32(await cmd.ExecuteScalarAsync(token));
            if (id <= 4) throw new InvalidOperationException("Choose a user database.");
            var first = resources.First(r => r.DatabaseId != null);
            var mapping = new DatabaseMapping(first.Database!, first.DatabaseId!.Value, server, target, id);
            cmd.CommandText = """
                SELECT TOP (1) 1 FROM sys.partitions p
                JOIN sys.tables t ON t.object_id=p.object_id
                JOIN sys.indexes i ON i.object_id=p.object_id AND i.index_id=p.index_id
                WHERE (@hobt IS NULL OR p.hobt_id=@hobt) AND (@obj IS NULL OR t.object_id=@obj)
                  AND (@schema IS NULL OR SCHEMA_NAME(t.schema_id)=@schema)
                  AND (@table IS NULL OR t.name=@table) AND (@index IS NULL OR i.name=@index)
                  AND i.is_disabled=0 AND i.is_hypothetical=0
                """;
            foreach (var r in resources.Where(r => r.DatabaseId != null && (r.HobtId != null || r.ObjectId != null))
                .DistinctBy(r => (r.HobtId, r.ObjectId, r.Schema, r.Table, r.Resource.IndexName)))
            {
                mapping.Resolve(r, server);
                cmd.Parameters.Clear();
                cmd.Parameters.Add("@hobt", SqlDbType.BigInt).Value = (object?)r.HobtId ?? DBNull.Value;
                cmd.Parameters.Add("@obj", SqlDbType.Int).Value = (object?)r.ObjectId ?? DBNull.Value;
                cmd.Parameters.Add("@schema", SqlDbType.NVarChar, 4000).Value = (object?)r.Schema ?? DBNull.Value;
                cmd.Parameters.Add("@table", SqlDbType.NVarChar, 4000).Value = (object?)r.Table ?? DBNull.Value;
                cmd.Parameters.Add("@index", SqlDbType.NVarChar, 4000).Value = (object?)r.Resource.IndexName ?? DBNull.Value;
                if (await cmd.ExecuteScalarAsync(token) == null)
                    throw new InvalidOperationException($"No matching metadata for {r.Resource.ObjectName} {r.Resource.IndexName}. Check the backup and permissions.");
            }
            token.ThrowIfCancellationRequested();
            Mapping = mapping;
            DialogResult = true;
        });
}
