using DeadlockAnalyser.Core.Interfaces;
using DeadlockAnalyser.Core.Models;
using DeadlockAnalyser.Core.Resources;
using DeadlockAnalyser.ViewModels.Shared;

namespace DeadlockAnalyser.ViewModels.Restore;

public sealed class RestoreDatabaseViewModel : SqlDialogViewModel
{
    private readonly IDatabaseCatalog catalog;
    private readonly IDatabaseMappingValidator validator;
    private readonly ResourceLocator[] resources;

    public RestoreDatabaseViewModel(IDatabaseCatalog catalog, IDatabaseMappingValidator validator,
        DeadlockGraph graph, string server, DatabaseMapping? current)
    {
        this.catalog = catalog;
        this.validator = validator;
        resources = graph.Resources.Where(r => !r.IsExchange).Select(r => ResourceLocator.From(graph, r)).ToArray();
        Servers = [.. new[] { server, "lpc:localhost", "localhost", @"(localdb)\MSSQLLocalDB" }.Distinct()];
        Server = server;
        Destination = current?.Target ?? "";
        CanMap = DatabaseMapping.CanMap(resources);
        if (!CanMap)
        {
            Original = "Mapping requires one captured database with an object or HoBT identifier.";
            return;
        }
        var source = resources.First(r => r.DatabaseId != null);
        Original = $"{source.Database} (ID {source.DatabaseId})";
    }

    public bool CanMap { get; }
    public string Original { get; }
    public string[] Servers { get; }
    public IReadOnlyList<string> Databases { get; private set; } = [];
    public DatabaseMapping? Mapping { get; private set; }

    public string Server
    {
        get;
        set
        {
            if (field == value || !CanEdit) return;
            field = value;
            Databases = [];
            Notify(nameof(Databases));
            Destination = "";
            Status = "";
            Notify();
        }
    } = "";

    public string Destination
    {
        get;
        set
        {
            if (field == value || !CanEdit) return;
            field = value;
            Mapping = null;
            Status = "";
            Notify();
        }
    } = "";

    private bool Ready()
    {
        if (!CanMap || !CanEdit) return false;
        if (!string.IsNullOrWhiteSpace(Server)) return true;
        Status = "Enter a server.";
        return false;
    }

    public async Task ListAsync()
    {
        if (!Ready()) return;
        await RunAsync("Checking SQL Server…", token => catalog.ListAsync(Server.Trim(), token),
            names =>
            {
                Databases = names;
                Notify(nameof(Databases));
                Notify(nameof(Destination));
                Status = $"{names.Count} accessible databases. Select the restored copy.";
            });
    }

    public async Task<bool> ApplyAsync()
    {
        if (!Ready()) return false;
        Mapping = null;
        var target = Destination.Trim();
        if (target.Length is 0 or > 128)
        {
            Status = "Choose a restored database.";
            return false;
        }
        await RunAsync("Checking SQL Server…",
            token => validator.ValidateAsync(Server.Trim(), target, resources, token),
            mapping => Mapping = mapping);
        return CanEdit && Mapping != null;
    }
}
