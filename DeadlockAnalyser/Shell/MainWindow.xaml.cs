using System.Windows;
using System.Windows.Controls;
using DeadlockAnalyser.Core.Cycles;
using DeadlockAnalyser.Core.Interfaces;
using DeadlockAnalyser.Core.Overview;
using DeadlockAnalyser.Overview;
using DeadlockAnalyser.Shared.Dialogs;

namespace DeadlockAnalyser.Shell;

public partial class MainWindow : Window
{
    private readonly IDeadlockFileReader files;
    private readonly IFilePicker picker;
    private readonly IDialogService dialogs;
    private readonly LockOverview Overview;
    private bool autoResolveResources;
    private string inspectionServer = "lpc:localhost";

    public MainWindow(IDeadlockFileReader files, IFilePicker picker, IDialogService dialogs, LockOverview overview)
    {
        this.files = files;
        this.picker = picker;
        this.dialogs = dialogs;
        Overview = overview;
        InitializeComponent();
        OverviewHost.Content = Overview;

        Overview.KeysChanged += ResourcesPanel.UpdateKeys;
        Overview.KeysChanged += AnalysisPanel.UpdateKeys;
        Overview.CycleSelected += AnalysisPanel.SelectCycle;
        Overview.InspectionRequested += (worker, frame) => InspectWorker(worker, frame);
        ProcessesPanel.InspectionRequested += worker => InspectWorker(worker);
        ResourcesPanel.InspectionRequested += worker => InspectWorker(worker);
        ResourcesPanel.ResourceRequested += InspectResource;
        AnalysisPanel.CycleRequested += index =>
        {
            Overview.SelectCycle(index);
            Views.SelectedItem = OverviewTab;
        };
        ComparisonPanel.GraphRequested += graph =>
        {
            Summary.SelectedIndex = graph.Number - 1;
            Views.SelectedItem = OverviewTab;
        };
        Closed += (_, _) => Overview.StopLookups();
    }

    private void SelectGraph(object sender, SelectionChangedEventArgs e)
    {
        var graph = (Summary.SelectedItem as GraphRow)?.Graph;
        var details = graph == null ? null : new GraphDetails(graph);
        var cycles = details == null ? new CycleList([], false) : CycleList.Build(details);
        ProcessesPanel.ShowGraph(details);
        ResourcesPanel.ShowGraph(details);
        AnalysisPanel.ShowCycles(cycles);
        Overview.ShowGraph(details, cycles, graph, inspectionServer, autoResolveResources);
    }

    private void InspectWorker(ProcessDetails worker, int? procedureFrame = null)
    {
        if (Summary.SelectedItem is not GraphRow source) return;
        var server = Overview.Server;
        var keys = Overview.Cache.Keys(source.Graph, server);
        var row = LockRow.Build(new GraphDetails(source.Graph), keyValues: keys)
            .First(r => ReferenceEquals(r.Worker.Process, worker.Process));
        if (dialogs.InspectSql(this, row, server, procedureFrame, Overview.Cache))
            Overview.RefreshStatements();
    }

    private void InspectResource(ResourceDetails item)
    {
        if (Summary.SelectedItem is not GraphRow source) return;
        var server = Overview.Server;
        var key = dialogs.InspectResource(this, server, source.Graph, item,
            Overview.Cache.Keys(source.Graph, server).GetValueOrDefault(item.Number), Overview.Cache.Mapping);
        if (key != null && ReferenceEquals(Summary.SelectedItem, source) && Overview.Server == server)
            Overview.RememberRecordKey(item.Number, key);
    }
}
