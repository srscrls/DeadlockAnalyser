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

    internal void ShowGraph(GraphDetails? graph)
    {
        Locks.ItemsSource = graph?.Resources.Select(r => new ResourceGridRow(r)).ToArray();
        ResourceNode.Visibility = graph?.Resources.Any(r => r.Resource.NodeId != null) == true
            ? Visibility.Visible : Visibility.Collapsed;
        Locks.SelectedIndex = Locks.Items.Count > 0 ? 0 : -1;
    }

    internal void UpdateKeys(IReadOnlyDictionary<int, KeyCandidate> keys)
    {
        if (Locks.ItemsSource is ResourceGridRow[] rows)
            foreach (var row in rows) row.UpdateKey(keys.GetValueOrDefault(row.Item.Number));
    }

    private void OpenResource(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { DataContext: ResourceGridRow { Item: { CanOpen: true } item } row }) return;
        Locks.SelectedItem = row;
        ResourceRequested?.Invoke(item);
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
            InspectionRequested?.Invoke(worker);
    }
}
