using DeadlockAnalyser.ViewModels.Resources;
using System.Windows;
using System.Windows.Controls;
using DeadlockAnalyser.Core.Overview;
using DeadlockAnalyser.Core.Resources.Keys;

namespace DeadlockAnalyser.Resources;

public partial class ResourcesView : UserControl
{
    public ResourcesView() => InitializeComponent();

    internal event Action<ProcessDetails>? InspectionRequested;
    internal event Action<ResourceDetails>? ResourceRequested;

    private ResourcesViewModel model = new(null);

    internal void ShowGraph(GraphDetails? graph)
    {
        model = new(graph);
        DataContext = model;
        ResourceNode.Visibility = model.ShowNode ? Visibility.Visible : Visibility.Collapsed;
        Locks.SelectedIndex = model.Rows.Length > 0 ? 0 : -1;
    }

    internal void UpdateKeys(IReadOnlyDictionary<int, KeyCandidate> keys) => model.UpdateKeys(keys);

    private void OpenResource(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { DataContext: ResourceGridRow { Item: { CanOpen: true } item } row }) return;
        Locks.SelectedItem = row;
        ResourceRequested?.Invoke(item);
    }

    private void SelectResource(object sender, SelectionChangedEventArgs e)
    {
        model.Select(Locks.SelectedItem as ResourceGridRow);
        Requests.ItemsSource = model.Requests;
        RequestEcid.Visibility = model.ShowEcid ? Visibility.Visible : Visibility.Collapsed;
        RequestActivity.Visibility = model.ShowActivity ? Visibility.Visible : Visibility.Collapsed;
        RequestType.Visibility = model.ShowRequestType ? Visibility.Visible : Visibility.Collapsed;
    }

    private void InspectRequest(object sender, RoutedEventArgs e)
    {
        if (sender is Button { DataContext: RequestDetails { Participant: { } worker } })
            InspectionRequested?.Invoke(worker);
    }
}
