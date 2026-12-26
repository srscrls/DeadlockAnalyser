using System.Windows;
using System.Windows.Controls;
using DeadlockAnalyser.Core.Analysis;
using DeadlockAnalyser.Core.Cycles;
using DeadlockAnalyser.Core.Resources.Keys;

namespace DeadlockAnalyser.Analysis;

public partial class AnalysisView : UserControl
{
    public AnalysisView() => InitializeComponent();

    private CycleList cycleList = new([], false);
    internal event Action<int>? CycleRequested;

    internal void SelectCycle(int index) => AnalysisPicker.SelectedIndex = index;

    internal void UpdateKeys(IReadOnlyDictionary<int, KeyCandidate> keys)
    {
        analysisKeys = keys;
        RefreshAnalysis();
    }

    internal void ShowCycles(CycleList cycles)
    {
        cycleList = cycles;
        analysisKeys = new Dictionary<int, KeyCandidate>();
        Report.Visibility = cycleList.Paths.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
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
            : "";
        AnalysisNote.Visibility = AnalysisNote.Text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
    }

    private IReadOnlyDictionary<int, KeyCandidate> analysisKeys = new Dictionary<int, KeyCandidate>();

    private void AnalyseSelection(object sender, SelectionChangedEventArgs e) => RefreshAnalysis();

    private void RefreshAnalysis()
    {
        var path = cycleList.Paths.ElementAtOrDefault(AnalysisPicker.SelectedIndex);
        Report.DataContext = path == null ? null : PatternReport.Build(path, analysisKeys);
        Report.ScrollToHome();
    }

    private void InspectCycle(object sender, RoutedEventArgs e)
    {
        if (AnalysisPicker.SelectedIndex >= 0) CycleRequested?.Invoke(AnalysisPicker.SelectedIndex);
    }
}
