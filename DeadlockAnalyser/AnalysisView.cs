using System.Windows;
using System.Windows.Controls;
using DeadlockAnalyser.Core;

namespace DeadlockAnalyser;

public partial class MainWindow
{
    private void LoadAnalysis()
    {
        AnalysisPicker.SelectedIndex = -1;
        AnalysisPicker.ItemsSource = cycleList.Paths.Select((path, index) =>
        {
            int exchanges = path.Count(step => step.Resource.Resource.IsExchange);
            string kind = exchanges == 0 ? "Locks" : exchanges == path.Length ? "Exchanges" : "Mixed";
            string victim = path.Any(step => step.Waiter.Participant!.IsVictim) ? " · victim" : "";
            return $"Cycle {index + 1} · {path.Length} workers · {kind}{victim}";
        }).ToArray();
        AnalysisPicker.SelectedIndex = cycleList.Paths.Count > 0 ? 0 : -1;
        AnalysisGraph.IsEnabled = cycleList.Paths.Count > 0;
        AnalysisNote.Text = cycleList.Truncated ? "Cycle search limit reached. Results are partial."
            : cycleList.Paths.Count == 0 ? "No resolved cycle available for analysis."
            : "Based on the XML snapshot. Confirm suspected causes with execution plans and transaction history.";
    }

    private void AnalyseSelection(object sender, SelectionChangedEventArgs e)
    {
        var path = cycleList.Paths.ElementAtOrDefault(AnalysisPicker.SelectedIndex);
        Report.DataContext = path == null ? null : CycleAnalysis.Analyse(path);
        Report.ScrollToHome();
    }

    private void InspectCycle(object sender, RoutedEventArgs e)
    {
        Overview.SelectCycle(AnalysisPicker.SelectedIndex);
        Views.SelectedItem = OverviewTab;
    }
}
