using System.Windows;
using System.Windows.Controls;
using DeadlockAnalyser.ViewModels.Shell;
using DeadlockAnalyser.Core.Overview;
using DeadlockAnalyser.Overview;
using DeadlockAnalyser.Shared.Dialogs;

namespace DeadlockAnalyser.Shell;

public partial class MainWindow : Window
{
    private readonly ShellViewModel model;
    private readonly IFilePicker picker;
    private readonly IDialogService dialogs;
    private readonly LockOverview Overview;

    public MainWindow(ShellViewModel model, IFilePicker picker, IDialogService dialogs, LockOverview overview)
    {
        this.model = model;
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
        Closed += (_, _) =>
        {
            fileImport.Discard();
            Overview.StopLookups();
        };
    }

    private void SelectGraph(object sender, SelectionChangedEventArgs e)
    {
        model.Select(Summary.SelectedItem as GraphRow);
        ProcessesPanel.ShowGraph(model.Details);
        ResourcesPanel.ShowGraph(model.Details);
        AnalysisPanel.ShowCycles(model.Cycles);
        Overview.ShowGraph(model.Details, model.Cycles, model.Selected?.Graph, model.Server, model.AutoResolve);
    }

    private void InspectWorker(ProcessDetails worker, int? procedureFrame = null)
    {
        if (model.Selected is not { } source || model.Details == null) return;
        var server = Overview.Server;
        var keys = Overview.Cache.Keys(source.Graph, server);
        var row = LockRow.Build(model.Details, keyValues: keys)
            .First(r => ReferenceEquals(r.Worker.Process, worker.Process));
        if (dialogs.InspectSql(this, row, server, procedureFrame, Overview.Cache))
        {
            Overview.Cache.ShareProcedures(model.Details);
            Overview.RefreshStatements();
        }
    }

    private void InspectResource(ResourceDetails item)
    {
        if (model.Selected is not { } source || model.Details == null) return;
        var server = Overview.Server;
        var key = dialogs.InspectResource(this, server, source.Graph, item,
            Overview.Cache.Keys(source.Graph, server).GetValueOrDefault(item.Number), Overview.Cache.Mapping);
        if (key != null && ReferenceEquals(model.Selected, source) && Overview.Server == server)
            Overview.RememberRecordKey(item.Number, key);
    }
}
