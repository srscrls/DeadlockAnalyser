using System.Windows;
using System.Windows.Controls;
using DeadlockAnalyser.Core.Overview;

namespace DeadlockAnalyser.Processes;

public partial class ProcessesView : UserControl
{
    public ProcessesView() => InitializeComponent();

    internal event Action<ProcessDetails>? InspectionRequested;

    internal void ShowGraph(GraphDetails? graph)
    {
        Workers.ItemsSource = graph?.Processes;
        WorkerEcid.Visibility = graph?.Processes.Any(p => p.Process.Ecid is not (null or "" or "0")) == true
            ? Visibility.Visible : Visibility.Collapsed;
        Workers.SelectedItem = graph?.Processes.FirstOrDefault(p => p.IsVictim) ?? graph?.Processes.FirstOrDefault();
        if (Workers.SelectedItem != null) Workers.ScrollIntoView(Workers.SelectedItem);
    }

    private void InspectProcess(object sender, RoutedEventArgs e)
    {
        if (Workers.SelectedItem is ProcessDetails worker) InspectionRequested?.Invoke(worker);
    }
}
