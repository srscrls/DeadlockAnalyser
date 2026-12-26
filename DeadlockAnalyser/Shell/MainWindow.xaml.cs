using System.Windows.Controls;
using System.Windows;
using DeadlockAnalyser.Core.Cycles;
using DeadlockAnalyser.Core.Interfaces;
using DeadlockAnalyser.Core.Models;
using DeadlockAnalyser.Core.Overview;
using DeadlockAnalyser.Overview;
using DeadlockAnalyser.Resources;
using DeadlockAnalyser.Shared.Dialogs;

namespace DeadlockAnalyser.Shell;

public partial class MainWindow : Window
{
    private CycleList cycleList = new([], false);

    private readonly IDeadlockFileReader files;
    private readonly IFilePicker picker;
    private readonly IDialogService dialogs;
    private readonly LockOverview Overview;

    public MainWindow(IDeadlockFileReader files, IFilePicker picker, IDialogService dialogs, LockOverview overview)
    {
        this.files = files;
        this.picker = picker;
        this.dialogs = dialogs;
        Overview = overview;
        InitializeComponent();
        OverviewHost.Content = Overview;
        Overview.KeysChanged += keys =>
        {
            analysisKeys = keys;
            RefreshAnalysis();
            if (Locks.ItemsSource is ResourceGridRow[] rows)
                foreach (var row in rows) row.UpdateKey(keys.GetValueOrDefault(row.Item.Number));
        };
        Closed += (_, _) => Overview.StopLookups();
        Overview.CycleSelected += index => AnalysisPicker.SelectedIndex = index;
    }

    private void SelectGraph(object sender, SelectionChangedEventArgs e)
    {
        var details = Summary.SelectedItem is GraphRow row ? new GraphDetails(row.Graph) : null;

        Workers.ItemsSource = details?.Processes;
        Locks.ItemsSource = details?.Resources.Select(r => new ResourceGridRow(r)).ToArray();
        ResourceNode.Visibility = details?.Resources.Any(r => r.Resource.NodeId != null) == true
            ? Visibility.Visible : Visibility.Collapsed;
        WorkerEcid.Visibility = details?.Processes.Any(p => p.Process.Ecid is not (null or "" or "0")) == true
            ? Visibility.Visible : Visibility.Collapsed;
        cycleList = details == null ? new([], false) : CycleList.Build(details);
        LoadAnalysis();
        Overview.ShowGraph(details, cycleList, (Summary.SelectedItem as GraphRow)?.Graph, inspectionServer, autoResolveResources);
        if (details is null) return;

        Workers.SelectedItem = details.Processes.FirstOrDefault(p => p.IsVictim) ?? details.Processes[0];
        Workers.ScrollIntoView(Workers.SelectedItem);
        Locks.SelectedIndex = 0;
    }

    private bool autoResolveResources;
    private string inspectionServer = "lpc:localhost";
}
