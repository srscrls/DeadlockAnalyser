using System.Windows;
using DeadlockAnalyser.Core.Caching;
using DeadlockAnalyser.Core.Comparison;
using DeadlockAnalyser.Core.Cycles;
using DeadlockAnalyser.Core.Interfaces;
using DeadlockAnalyser.Core.Models;
using DeadlockAnalyser.Core.Overview;
using DeadlockAnalyser.Core.Resources.Keys;
using DeadlockAnalyser.Core.Resources;
using DeadlockAnalyser.Core.Sources;
using DeadlockAnalyser.DatabaseMappingUI;
using DeadlockAnalyser.DeadlockWalkthrough;
using DeadlockAnalyser.ExtendedEvents;
using DeadlockAnalyser.Inspection;
using DeadlockAnalyser.Resources.Pages;
using DeadlockAnalyser.Resources.Records;
using DeadlockAnalyser.Sources;

namespace DeadlockAnalyser.Shared.Dialogs;

internal sealed class DialogService(
    IExtendedEventsReader events,
    IDatabaseCatalog catalog,
    IDatabaseMappingValidator validator,
    IKeyRecordReader keys,
    IPageReader pages,
    ISqlDependencyReader dependencies,
    ISqlDefinitionReader definitions,
    ISqlFileReader sqlFiles,
    IFilePicker picker) : IDialogService
{
    public (DeadlockImportResult Result, string Server, bool AutoResolve)? ImportEvents(Window owner)
    {
        var dialog = new EventWindow(events) { Owner = owner };
        return dialog.ShowDialog() == true && dialog.Result is { } result
            ? (result, dialog.SelectedServer, dialog.AutoResolveResources) : null;
    }

    public DatabaseMapping? ChooseRestore(Window owner, DeadlockGraph graph, string server, DatabaseMapping? current)
    {
        var dialog = new RestoreWindow(catalog, validator, graph, server, current) { Owner = owner };
        return dialog.ShowDialog() == true ? dialog.Mapping : null;
    }

    public KeyCandidate? InspectResource(Window owner, string server, DeadlockGraph graph,
        ResourceDetails resource, KeyCandidate? expected, DatabaseMapping? mapping)
    {
        if (resource.HasPage && resource.Rid == null)
        {
            var page = new PageWindow(pages, server, ResourceLocator.From(graph, resource.Resource), mapping) { Owner = owner };
            page.ShowDialog();
            return null;
        }

        var record = new RecordWindow(keys, server, graph, resource.Resource, resource.Number, expected, mapping) { Owner = owner };
        record.ShowDialog();
        return resource.Rid == null ? record.ResolvedKey : null;
    }

    public bool InspectSql(Window owner, LockRow row, string server, int? frame, ResolutionCache cache)
    {
        var dialog = new SqlInspector(this, dependencies, row, server, frame) { Owner = owner, Cache = cache };
        dialog.ShowDialog();
        return dialog.SourceChanged;
    }

    public bool Walkthrough(Window owner, GraphDetails graph, CycleList cycles, int selected,
        IReadOnlyDictionary<int, KeyCandidate> values, string server, ResolutionCache cache, DeadlockGraph? capture)
    {
        var dialog = new WalkthroughWindow(this, dependencies, graph, cycles, selected, values, server, cache, capture) { Owner = owner };
        dialog.ShowDialog();
        return dialog.SourceChanged;
    }

    public (SqlSource Selection, SqlDependency? Target)? ChooseSource(Window owner, LockRow row, string server,
        int index, SqlSource current, IReadOnlyDictionary<SqlDependency, (int Depth, SqlSource? Source)>? options, DatabaseMapping? mapping)
    {
        var dialog = new SqlSourceWindow(definitions, sqlFiles, picker, row, server, index, current, options, mapping) { Owner = owner };
        return dialog.ShowDialog() == true ? (dialog.Selection, dialog.Target) : null;
    }
}
