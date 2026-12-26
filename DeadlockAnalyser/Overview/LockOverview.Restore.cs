using System.Windows;
using DeadlockAnalyser.Core.Caching;
using DeadlockAnalyser.Core.Models;

namespace DeadlockAnalyser.Overview;

public partial class LockOverview
{
    private ResolutionCache originalCache = new();
    private readonly Dictionary<DeadlockGraph, ResolutionCache> restored = new(ReferenceEqualityComparer.Instance);
    private string originalServer = "";

    private void ChooseRestore(object sender, RoutedEventArgs e)
    {
        if (capture == null || graph == null) return;
        var selected = PathPicker.SelectedIndex;
        if (sender == UseRestore && UseRestore.IsChecked != true)
        {
            restored.Remove(capture);
            ShowGraph(graph, paths, capture, originalServer);
            PathPicker.SelectedIndex = selected;
            return;
        }

        var mapping = dialogs.ChooseRestore(Window.GetWindow(this), capture, KeyServer.Text.Trim(), Cache.Mapping);
        if (mapping == null)
        {
            UseRestore.IsChecked = Cache.Mapping != null;
            return;
        }
        if (Cache.Mapping == null) originalServer = KeyServer.Text.Trim();
        restored[capture] = new ResolutionCache { Mapping = mapping };
        ShowGraph(graph, paths, capture, originalServer, autoLoad: true);
        PathPicker.SelectedIndex = selected;
    }

    private string SelectTarget(DeadlockGraph? source, string server)
    {
        originalServer = server;
        Cache = source == null ? originalCache : restored.GetValueOrDefault(source, originalCache);
        var mapping = Cache.Mapping;
        UseRestore.IsChecked = KeyServer.IsReadOnly = mapping != null;
        RestoreInfo.Visibility = mapping == null ? Visibility.Collapsed : Visibility.Visible;
        RestoreInfo.Content = $"Restored · {mapping?.Label}   |   Change…";
        return mapping?.Server ?? server;
    }
}
