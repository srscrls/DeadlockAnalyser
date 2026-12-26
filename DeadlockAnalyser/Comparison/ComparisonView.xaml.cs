using System.Windows;
using System.Windows.Controls;
using DeadlockAnalyser.Core.Comparison;

namespace DeadlockAnalyser.Comparison;

public partial class ComparisonView : UserControl
{
    public ComparisonView() => InitializeComponent();

    internal event Action<Snapshot>? GraphRequested;

    internal void ShowBatch(ComparisonBatch batch)
    {
        Patterns.ItemsSource = batch.Groups;
        Patterns.SelectedIndex = batch.Groups.Length > 0 ? 0 : -1;
    }

    private void SelectPattern(object sender, SelectionChangedEventArgs e)
    {
        var group = Patterns.SelectedItem as PatternGroup;
        var matches = group?.Matches ?? [];
        LeftGraph.ItemsSource = RightGraph.ItemsSource = matches;
        LeftGraph.SelectedIndex = matches.Length > 0 ? 0 : -1;
        RightGraph.SelectedIndex = matches.Length > 1 ? 1 : -1;
        PatternText.Text = group?.Value ?? "";
    }

    private void CompareGraphs(object sender, SelectionChangedEventArgs e)
    {
        var left = LeftGraph.SelectedItem as Snapshot;
        var right = RightGraph.SelectedItem as Snapshot;
        InspectLeft.IsEnabled = left != null;
        InspectRight.IsEnabled = right != null;
        Difference.ItemsSource = left != null && right != null ? ComparisonBatch.Compare(left, right).ToArray() : null;
        CompareHint.Text = left == null ? "Open XML or XDL files to compare graphs." :
            right == null ? "Select at least two distinct graphs when opening files." :
            left == right ? "Both selections refer to the same graph." : "Select a pattern to limit both lists to matching graphs.";
    }

    private void InspectMatch(object sender, RoutedEventArgs e)
    {
        if ((sender == InspectLeft ? LeftGraph : RightGraph).SelectedItem is not Snapshot graph) return;
        GraphRequested?.Invoke(graph);
    }
}
