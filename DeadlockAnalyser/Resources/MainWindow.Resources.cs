using System.Windows.Controls;
using System.Windows;
using DeadlockAnalyser.Core.Models;
using DeadlockAnalyser.Core.Overview;
using DeadlockAnalyser.Resources;

namespace DeadlockAnalyser.Shell;

public partial class MainWindow
{
    private void OpenResource(object sender, RoutedEventArgs e)
    {
        if (Summary.SelectedItem is not GraphRow source ||
            sender is not Button { DataContext: ResourceGridRow { Item: { CanOpen: true } item } row }) return;
        Locks.SelectedItem = row;
        var server = Overview.KeyServer.Text.Trim();
        var key = dialogs.InspectResource(this, server, source.Graph, item,
            Overview.Cache.Keys(source.Graph, server).GetValueOrDefault(item.Number), Overview.Cache.Mapping);
        if (key != null && ReferenceEquals(Summary.SelectedItem, source)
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
