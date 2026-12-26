using System.Windows;
using System.Windows.Controls;
using DeadlockAnalyser.ViewModels.Analysis;
using DeadlockAnalyser.Core.Cycles;
using DeadlockAnalyser.Core.Resources.Keys;

namespace DeadlockAnalyser.Analysis;

public partial class AnalysisView : UserControl
{
    public AnalysisView() => InitializeComponent();

    private AnalysisViewModel model = new(new([], false));
    internal event Action<int>? CycleRequested;

    internal void SelectCycle(int index) => AnalysisPicker.SelectedIndex = index;

    internal void UpdateKeys(IReadOnlyDictionary<int, KeyCandidate> keys)
    {
        model.UpdateKeys(keys);
        RefreshAnalysis();
    }

    internal void ShowCycles(CycleList cycles)
    {
        model = new(cycles);
        Report.Visibility = model.HasCycles ? Visibility.Visible : Visibility.Collapsed;
        AnalysisPicker.SelectedIndex = -1;
        AnalysisPicker.ItemsSource = model.Labels;
        AnalysisPicker.SelectedIndex = model.HasCycles ? 0 : -1;
        AnalysisGraph.IsEnabled = model.HasCycles;
        AnalysisNote.Text = model.Note;
        AnalysisNote.Visibility = model.Note.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
    }

    private void AnalyseSelection(object sender, SelectionChangedEventArgs e) => RefreshAnalysis();

    private void RefreshAnalysis()
    {
        Report.DataContext = model.ReportFor(AnalysisPicker.SelectedIndex);
        Report.ScrollToHome();
    }

    private void InspectCycle(object sender, RoutedEventArgs e)
    {
        if (AnalysisPicker.SelectedIndex >= 0) CycleRequested?.Invoke(AnalysisPicker.SelectedIndex);
    }
}
