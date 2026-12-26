using DeadlockAnalyser.ViewModels.Processes;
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
        var model = new ProcessesViewModel(graph);
        DataContext = model;
        WorkerEcid.Visibility = model.ShowEcid ? Visibility.Visible : Visibility.Collapsed;
        Workers.SelectedItem = model.InitialWorker;
        if (Workers.SelectedItem != null) Workers.ScrollIntoView(Workers.SelectedItem);
    }

    private void InspectProcess(object sender, RoutedEventArgs e)
    {
        if (Workers.SelectedItem is ProcessDetails worker) InspectionRequested?.Invoke(worker);
    }
}
