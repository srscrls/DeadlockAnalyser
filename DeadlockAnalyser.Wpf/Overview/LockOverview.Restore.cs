using System.Windows;
using DeadlockAnalyser.ViewModels.Overview;
using DeadlockAnalyser.Core.Models;

namespace DeadlockAnalyser.Overview;

public partial class LockOverview
{
    private ResolutionSession session = new();

    private void ChooseRestore(object sender, RoutedEventArgs e)
    {
        if (capture == null || graph == null) return;
        var selected = PathPicker.SelectedIndex;
        if (sender == UseRestore && UseRestore.IsChecked != true)
        {
            session.Unmap(capture);
            ShowGraph(graph, paths, capture, session.OriginalServer);
            PathPicker.SelectedIndex = selected;
            return;
        }

        var mapping = dialogs.ChooseRestore(Window.GetWindow(this), capture, KeyServer.Text.Trim(), Cache.Mapping);
        if (mapping == null)
        {
            UseRestore.IsChecked = Cache.Mapping != null;
            return;
        }
        session.Map(capture, KeyServer.Text.Trim(), mapping);
        ShowGraph(graph, paths, capture, session.OriginalServer, autoLoad: true);
        PathPicker.SelectedIndex = selected;
    }

    private string SelectTarget(DeadlockGraph? source, string server)
    {
        var target = session.Select(source, server);
        var mapping = Cache.Mapping;
        UseRestore.IsChecked = KeyServer.IsReadOnly = mapping != null;
        RestoreInfo.Visibility = mapping == null ? Visibility.Collapsed : Visibility.Visible;
        RestoreInfo.Content = $"Restored · {mapping?.Label}   |   Change…";
        return target;
    }
}
