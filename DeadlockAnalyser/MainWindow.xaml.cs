using System.Windows;
using System.Windows.Controls;
using DeadlockAnalyser.Core;

namespace DeadlockAnalyser;

public partial class MainWindow : Window
{
    private CycleList cycleList = new([], false);

    public MainWindow()
    {
        InitializeComponent();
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

    private void InspectProcess(object sender, RoutedEventArgs e)
    {
        if (Workers.SelectedItem is ProcessDetails worker) InspectWorker(worker);
    }

    internal void InspectWorker(ProcessDetails worker, int? procedureFrame = null, string? server = null)
    {
        if (Summary.SelectedItem is not GraphRow source) return;
        var keys = Overview.Cache.Keys(source.Graph, server ?? Overview.KeyServer.Text.Trim());
        var row = LockRow.Build(new GraphDetails(source.Graph), keyValues: keys).First(r => ReferenceEquals(r.Worker.Process, worker.Process));
        var inspector = new SqlInspector(row, server ?? Overview.KeyServer.Text.Trim(), procedureFrame) { Owner = this, Cache = Overview.Cache };
        inspector.ShowDialog();
        if (inspector.SourceChanged) Overview.RefreshStatements();
    }

    private void OpenResource(object sender, RoutedEventArgs e)
    {
        if (Summary.SelectedItem is not GraphRow source ||
            sender is not Button { DataContext: ResourceGridRow { Item: { CanOpen: true } item } row }) return;
        Locks.SelectedItem = row;
        var server = Overview.KeyServer.Text.Trim();
        Window dialog = item.HasPage && item.Rid == null
            ? new PageWindow(server, ResourceLocator.From(source.Graph, item.Resource), Overview.Cache.Mapping)
            : new RecordWindow(server, source.Graph, item.Resource, item.Number,
                Overview.Cache.Keys(source.Graph, server).GetValueOrDefault(item.Number), Overview.Cache.Mapping);
        dialog.Owner = this;
        dialog.ShowDialog();
        if (item.Rid == null && dialog is RecordWindow { ResolvedKey: { } key } && ReferenceEquals(Summary.SelectedItem, source)
            && Overview.KeyServer.Text.Trim() == server)
            Overview.RememberRecordKey(item.Number, key);
    }

    private void SelectResource(object sender, SelectionChangedEventArgs e)
    {
        var requests = (Locks.SelectedItem as ResourceGridRow)?.Item.Requests ?? [];
        Requests.ItemsSource = requests;
        RequestEcid.Visibility = requests.Any(r => r.Participant?.Process.Ecid is not (null or "" or "0"))
            ? Visibility.Visible : Visibility.Collapsed;
        RequestActivity.Visibility = requests.Any(r => !string.IsNullOrWhiteSpace(r.Activity))
            ? Visibility.Visible : Visibility.Collapsed;
        RequestType.Visibility = requests.Any(r => !string.IsNullOrWhiteSpace(r.Request.RequestType))
            ? Visibility.Visible : Visibility.Collapsed;
    }

    private void InspectRequest(object sender, RoutedEventArgs e)
    {
        if (sender is Button { DataContext: RequestDetails { Participant: { } worker } })
            InspectWorker(worker, server: Overview.KeyServer.Text.Trim());
    }
}

public record GraphRow(int Number, DeadlockGraph Graph)
{
    public string Source { get; init; } = "";
    public string Label => $"#{Number}   {Source}    |    Processes: {Processes}    |    Resources: {Resources}    |    Exchanges: {Graph.Resources.Count(r => r.IsExchange)}    |    Victims: {Victims}";
    public int Processes => Graph.Processes.Length;
    public int Resources => Graph.Resources.Length;
    public string Victims => Graph.Victims.Length == 0 ? "Unspecified" : string.Join(", ", Graph.Victims);
}
