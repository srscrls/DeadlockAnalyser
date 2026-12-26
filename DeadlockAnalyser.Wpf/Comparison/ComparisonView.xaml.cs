using DeadlockAnalyser.ViewModels.Comparison;
using System.Windows;
using System.Windows.Controls;
using DeadlockAnalyser.Core.Comparison;

namespace DeadlockAnalyser.Comparison;

public partial class ComparisonView : UserControl
{
    public ComparisonView() => InitializeComponent();

    internal event Action<Snapshot>? GraphRequested;

    private ComparisonViewModel model = new(null);

    internal void ShowBatch(PatternGroup[] groups)
    {
        Patterns.ItemsSource = groups;
        Patterns.SelectedIndex = groups.Length > 0 ? 0 : -1;
    }

    private void SelectPattern(object sender, SelectionChangedEventArgs e)
    {
        model = new(Patterns.SelectedItem as PatternGroup);
        LeftGraph.ItemsSource = RightGraph.ItemsSource = model.Matches;
        LeftGraph.SelectedItem = model.InitialLeft;
        RightGraph.SelectedItem = model.InitialRight;
        PatternText.Text = model.Pattern;
    }

    private void CompareGraphs(object sender, SelectionChangedEventArgs e)
    {
        var left = LeftGraph.SelectedItem as Snapshot;
        var right = RightGraph.SelectedItem as Snapshot;
        InspectLeft.IsEnabled = left != null;
        InspectRight.IsEnabled = right != null;
        model.Compare(left, right);
        Difference.ItemsSource = model.Differences;
        CompareHint.Text = model.Hint;
    }

    private void InspectMatch(object sender, RoutedEventArgs e)
    {
        if ((sender == InspectLeft ? LeftGraph : RightGraph).SelectedItem is not Snapshot graph) return;
        GraphRequested?.Invoke(graph);
    }
}
