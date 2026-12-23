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
        Closed += (_, _) => Overview.StopLookups();
        Overview.CycleSelected += index => AnalysisPicker.SelectedIndex = index;
    }

    private void SelectGraph(object sender, SelectionChangedEventArgs e)
    {
        var details = Summary.SelectedItem is GraphRow row ? new GraphDetails(row.Graph) : null;

        Workers.ItemsSource = details?.Processes;
        Locks.ItemsSource = details?.Resources;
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
        var keys = Overview.Cache.Keys(source.Graph, server ?? inspectionServer);
        var row = LockRow.Build(new GraphDetails(source.Graph), keyValues: keys).First(r => ReferenceEquals(r.Worker.Process, worker.Process));
        var inspector = new SqlInspector(row, server ?? inspectionServer, procedureFrame) { Owner = this, Cache = Overview.Cache };
        if (procedureFrame.HasValue) inspector.ProcedureExplanation += Overview.RememberExplanation;
        inspector.ShowDialog();
    }

    private void InspectResource(object sender, RoutedEventArgs e) =>
        ShowMetadata((Locks.SelectedItem as ResourceDetails)?.Resource);

    internal void ShowMetadata(Resource? resource)
    {
        if (Summary.SelectedItem is not GraphRow source) return;
        new MetadataWindow(source.Graph, resource, inspectionServer) { Owner = this }.ShowDialog();
    }

    private void SelectResource(object sender, SelectionChangedEventArgs e)
    {
        Requests.ItemsSource = (Locks.SelectedItem as ResourceDetails)?.Requests;
        Requests.SelectedIndex = 0;
    }

    private void SelectRequest(object sender, SelectionChangedEventArgs e)
    {
        Jump.IsEnabled = Requests.SelectedItem is RequestDetails { Participant: not null };
    }

    private void GoToProcess(object sender, RoutedEventArgs e)
    {
        if (Requests.SelectedItem is not RequestDetails { Participant: { } process }) return;
        Views.SelectedItem = ProcessesTab;
        Workers.SelectedItem = process;
        Workers.ScrollIntoView(process);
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
