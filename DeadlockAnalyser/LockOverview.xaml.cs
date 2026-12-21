using System.Windows;
using System.Windows.Controls;
using DeadlockAnalyser.Core;

namespace DeadlockAnalyser;

public partial class LockOverview : UserControl
{
    private GraphDetails? graph;
    private CycleList paths = new([], false);

    public LockOverview()
    {
        InitializeComponent();
        OverviewGrid.LayoutUpdated += (_, _) => Arrows.Update(OverviewGrid);
    }

    private void InspectResource(object sender, RoutedEventArgs e)
    {
        if (OverviewGrid.SelectedItem is not LockRow row || Window.GetWindow(this) is not MainWindow main) return;
        var entries = row.Requested.Concat(row.Held);
        var entry = entries.FirstOrDefault(e => e.IsCurrent) ?? entries.FirstOrDefault(e => !e.Exchange);
        main.ShowMetadata(entry?.Resource.Resource);
    }

    private void InspectSql(object sender, RoutedEventArgs e)
    {
        if (OverviewGrid.SelectedItem is LockRow row && Window.GetWindow(this) is MainWindow main)
            main.InspectWorker(row.Worker);
    }

    private void CardLoaded(object sender, System.Windows.RoutedEventArgs e)
    {
        Arrows.Register((Border)sender);
        Arrows.Update(OverviewGrid);
    }

    private void CardUnloaded(object sender, System.Windows.RoutedEventArgs e)
    {
        Arrows.Unregister((Border)sender);
        Arrows.Update(OverviewGrid);
    }

    private void TraceCard(object sender, System.Windows.Input.MouseEventArgs e) =>
        Arrows.Update(OverviewGrid);

    public void ShowGraph(GraphDetails? details, CycleList cycles)
    {
        graph = details;
        paths = cycles;
        PathPicker.Items.Clear();
        PathPicker.Items.Add("All workers");
        int i = 0;
        foreach (var path in paths.Paths)
            PathPicker.Items.Add($"Cycle {++i} · {path.Length} workers");
        PathPicker.IsEnabled = i > 0;
        PathPicker.SelectedIndex = 0;
    }

    public event Action<int>? CycleSelected;
    private LockRow[] cycleRows = [];
    private WalkthroughStep[] steps = [];
    private int position = -1;

    public void SelectCycle(int index)
    {
        PathPicker.SelectedIndex = index + 1;
        if (position >= 0) EndWalk();
    }

    private void StartWalk(object sender, RoutedEventArgs e)
    {
        if (PathPicker.SelectedIndex == 0) PathPicker.SelectedIndex = 1;
        if (steps.Length == 0) return;
        ShowStep(0);
    }

    private void MoveStep(object sender, RoutedEventArgs e) =>
        ShowStep(position + (sender == NextStep ? 1 : -1));

    private void ShowStep(int index)
    {
        if (index < 0 || index >= steps.Length) return;
        position = index;
        var step = steps[index];
        WalkPanel.Visibility = Visibility.Visible;
        Legend.Visibility = Visibility.Collapsed;
        StartButton.Content = "Restart";
        BackStep.IsEnabled = index > 0;
        NextStep.IsEnabled = index < steps.Length - 1;
        StepNumber.Text = $"Step {index + 1} of {steps.Length}";
        Story.Text = step.Description + (NextStep.IsEnabled ? "" : "   •   Circular wait complete");
        DisplayRows(WalkthroughStep.Reveal(cycleRows, steps, index), step.WorkerIndex);
    }

    private void ShowComplete(object sender, RoutedEventArgs e) => EndWalk();

    private void EndWalk()
    {
        position = -1;
        WalkPanel.Visibility = Visibility.Collapsed;
        Legend.Visibility = Visibility.Visible;
        StartButton.Content = "Step through";
        StartButton.IsEnabled = paths.Paths.Count > 0;
        DisplayRows(cycleRows, 0);
    }

    private void DisplayRows(LockRow[] rows, int selected)
    {
        OverviewGrid.ItemsSource = rows;
        if (rows.Length == 0) return;
        OverviewGrid.SelectedIndex = selected;
        OverviewGrid.ScrollIntoView(rows[selected]);
    }

    private void SelectPath(object sender, SelectionChangedEventArgs e)
    {
        if (PathPicker.SelectedIndex < 0) return;
        var path = paths.Paths.ElementAtOrDefault(PathPicker.SelectedIndex - 1);
        var rows = graph == null ? [] : LockRow.Build(graph, path);
        OverviewGrid.Items.SortDescriptions.Clear();
        foreach (var column in OverviewGrid.Columns) column.SortDirection = null;
        OverviewGrid.CanUserSortColumns = path == null;
        cycleRows = rows;
        steps = path == null ? [] : WalkthroughStep.Build(rows);
        if (path != null) CycleSelected?.Invoke(PathPicker.SelectedIndex - 1);
        var victims = rows.Where(r => r.Worker.IsVictim).Select(r => r.Session).ToArray();
        string victim = victims.Length == 0 ? "No victim shown" : "Victim · " + string.Join(", ", victims);
        Headline.Text = graph == null ? "Open a deadlock to see who is waiting for whom." :
            path == null ? $"{victim}     |     {rows.Length} workers     |     {paths.Paths.Count}{(paths.Truncated ? "+" : "")} {(paths.Paths.Count == 1 ? "cycle" : "cycles")}"
            : $"{victim}     |     Follow the rows down and back to the first worker";
        EndWalk();
    }
}
