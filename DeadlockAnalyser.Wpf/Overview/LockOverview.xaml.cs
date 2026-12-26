using DeadlockAnalyser.ViewModels.Overview;
using System.Windows.Controls;
using System.Windows;
using DeadlockAnalyser.Core.Caching;
using DeadlockAnalyser.Core.Cycles;
using DeadlockAnalyser.Core.DeadlockWalkthrough;
using DeadlockAnalyser.Core.Models;
using DeadlockAnalyser.Core.Overview;
using DeadlockAnalyser.Core.Resources.Keys;
using DeadlockAnalyser.Shared.Dialogs;

namespace DeadlockAnalyser.Overview;

public partial class LockOverview : UserControl
{
    private GraphDetails? graph;
    private CycleList paths = new([], false);

    private readonly IDialogService dialogs;
    private readonly OverviewResolutionViewModel resolution;
    private IReadOnlyDictionary<int, KeyCandidate> keyValues => resolution.Values;

    public LockOverview(IDialogService dialogs, OverviewResolutionViewModel resolution)
    {
        this.dialogs = dialogs;
        this.resolution = resolution;
        InitializeComponent();
        resolution.Changed += UpdateControls;
        resolution.StatementsChanged += UpdateBadges;
        resolution.KeysChanged += RefreshCards;
        KeyServer.TextChanged += ServerChanged;
        OverviewGrid.LayoutUpdated += (_, _) => Arrows.Update(OverviewGrid);
    }

    private void OpenPage(object sender, RoutedEventArgs e)
    {
        if (capture == null || sender is not Button { DataContext: LockEntry { HasPage: true } entry }) return;
        dialogs.InspectResource(Window.GetWindow(this), KeyServer.Text.Trim(), capture, entry.Resource, entry.Candidate, Cache.Mapping);
    }

    private void OpenRecord(object sender, RoutedEventArgs e)
    {
        if (capture == null || sender is not Button { DataContext: LockEntry entry } ||
            entry.KeyValue == null || entry.Candidate != keyValues.GetValueOrDefault(entry.Number)) return;
        dialogs.InspectResource(Window.GetWindow(this), KeyServer.Text.Trim(), capture, entry.Resource, entry.Candidate, Cache.Mapping);
    }

    internal string Server => KeyServer.Text.Trim();
    internal event Action<ProcessDetails, int>? InspectionRequested;

    private void OpenProcedure(object sender, RoutedEventArgs e)
    {
        if (sender is Button { DataContext: LockRow row } && row.Worker.HasProcedure)
            InspectionRequested?.Invoke(row.Worker, row.Worker.ProcedureFrameIndex);
    }


    private readonly HashSet<ContentControl> badges = [];

    private void BadgeLoaded(object sender, RoutedEventArgs e)
    {
        badges.Add((ContentControl)sender);
        UpdateBadge((ContentControl)sender);
    }

    private void BadgeUnloaded(object sender, RoutedEventArgs e) => badges.Remove((ContentControl)sender);
    private void BadgeChanged(object sender, DependencyPropertyChangedEventArgs e) => UpdateBadge((ContentControl)sender);
    private void UpdateBadges()
    {
        foreach (var badge in badges) UpdateBadge(badge);
    }

    private void UpdateBadge(ContentControl badge)
    {
        badge.Content = badge.DataContext is LockEntry e ? resolution.Badge(e) : null;
        badge.Visibility = badge.Content == null ? Visibility.Collapsed : Visibility.Visible;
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

    internal ResolutionCache Cache => session.Cache;

    internal void BeginImport()
    {
        StopLookups();
        session = new();
    }

    private DeadlockGraph? capture;
    internal event Action<IReadOnlyDictionary<int, KeyCandidate>>? KeysChanged;

    internal void RememberRecordKey(int number, KeyCandidate value) => resolution.RememberRecordKey(number, value);

    private void ServerChanged(object sender, TextChangedEventArgs e)
    {
        bool hadKeys = keyValues.Count > 0;
        resolution.Select(graph, capture, Cache, Server);
        if (hadKeys || keyValues.Count > 0) RefreshCards();
    }

    private void RefreshCards()
    {
        KeysChanged?.Invoke(keyValues);
        if (graph == null) return;
        var selected = (OverviewGrid.SelectedItem as LockRow)?.Worker;
        model.Select(PathPicker.SelectedIndex, keyValues);
        if (position >= 0) ShowStep(position);
        else DisplayRows(model.Rows, Math.Max(0, Array.FindIndex(model.Rows, r => r.Worker == selected)));
    }

    internal void StopLookups() => resolution.Stop();

    internal void RefreshStatements() => _ = resolution.InspectAsync();

    private OverviewViewModel model = new(null, new([], false));

    private void OpenWalkthrough(object sender, RoutedEventArgs e)
    {
        if (graph == null || !model.UseModal) return;
        if (dialogs.Walkthrough(Window.GetWindow(this), graph, paths, Math.Max(0, PathPicker.SelectedIndex - 1),
                keyValues, KeyServer.Text.Trim(), Cache, capture))
            RefreshStatements();
    }

    private void UpdateControls()
    {
        WalkthroughButton.IsEnabled = model.UseModal && !resolution.Busy;
        RefreshResources.IsEnabled = resolution.CanRefresh;
        KeyServer.IsEnabled = !resolution.ReadingKeys;
        ResolveKeys.Content = resolution.ReadingKeys ? "Cancel" : "Resolve keys";
        ResolveKeys.IsEnabled = resolution.CanResolve;
        KeyStatus.Text = resolution.KeyStatus;
        KeyStatus.ToolTip = resolution.KeyDetails;
        ProcedureStatus.Text = resolution.ProcedureStatus;
    }

    private async void RefreshSelected(object sender, RoutedEventArgs e) => await resolution.RefreshAsync();

    private async void LookupKeys(object sender, RoutedEventArgs e)
    {
        if (resolution.ReadingKeys) resolution.CancelKeys();
        else await resolution.ResolveAsync();
    }

    public void ShowGraph(GraphDetails? details, CycleList cycles, DeadlockGraph? source, string server, bool autoLoad = false)
    {
        capture = source;
        server = SelectTarget(source, server);
        KeyServer.TextChanged -= ServerChanged;
        KeyServer.Text = server;
        KeyServer.TextChanged += ServerChanged;
        graph = details;
        paths = cycles;
        model = new(details, cycles);
        resolution.Select(details, source, Cache, server);
        bool keys = resolution.HasKeys;
        bool procedures = details?.Processes.Any(p => p.HasProcedure) == true;
        KeyTools.Visibility = keys || procedures || details?.Resources.Any(r => r.HasPage) == true ? Visibility.Visible : Visibility.Collapsed;
        ResolveKeys.Visibility = KeyStatus.Visibility = keys ? Visibility.Visible : Visibility.Collapsed;
        WalkthroughButton.Visibility = model.UseModal ? Visibility.Visible : Visibility.Collapsed;
        StartButton.Visibility = model.UseModal ? Visibility.Collapsed : Visibility.Visible;
        KeysChanged?.Invoke(keyValues);
        // Equal cycle labels can preserve the previous selection across graphs or database mappings.
        PathPicker.SelectedIndex = -1;
        PathPicker.ItemsSource = model.Choices;
        PathPicker.IsEnabled = model.Choices.Length > 1;
        PathPicker.SelectedIndex = model.InitialIndex;
        _ = resolution.LoadAsync(autoLoad);
    }

    public event Action<int>? CycleSelected;
    private int position = -1;

    public void SelectCycle(int index)
    {
        PathPicker.SelectedIndex = index + 1;
        if (position >= 0) EndWalk();
    }

    private void StartWalk(object sender, RoutedEventArgs e)
    {
        if (PathPicker.SelectedIndex == 0) PathPicker.SelectedIndex = 1;
        if (model.Steps.Length == 0) return;
        ShowStep(0);
    }

    private void MoveStep(object sender, RoutedEventArgs e) =>
        ShowStep(position + (sender == NextStep ? 1 : -1));

    private void ShowStep(int index)
    {
        if (index < 0 || index >= model.Steps.Length) return;
        position = index;
        var step = model.Steps[index];
        WalkPanel.Visibility = Visibility.Visible;
        Legend.Visibility = Visibility.Collapsed;
        StartButton.Content = "Restart";
        BackStep.IsEnabled = index > 0;
        NextStep.IsEnabled = index < model.Steps.Length - 1;
        StepNumber.Text = $"Step {index + 1} of {model.Steps.Length}";
        Story.Text = step.Description + (NextStep.IsEnabled ? "" : "   •   Circular wait complete");
        DisplayRows(WalkthroughStep.Reveal(model.Rows, model.Steps, index), step.WorkerIndex);
    }

    private void ShowComplete(object sender, RoutedEventArgs e) => EndWalk();

    private void EndWalk()
    {
        position = -1;
        WalkPanel.Visibility = Visibility.Collapsed;
        Legend.Visibility = Visibility.Visible;
        StartButton.Content = "Step through";
        StartButton.IsEnabled = !model.UseModal && paths.Paths.Count > 0;
        DisplayRows(model.Rows, 0);
    }

    private void DisplayRows(LockRow[] rows, int selected)
    {
        var victims = rows.Where(r => r.ShowVictim).Select(r => r.Session).ToArray();
        VictimBanner.Visibility = victims.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        VictimText.Text = (victims.Length == 1 ? "Victim · " : "Victims · ") + string.Join(", ", victims);
        OverviewGrid.ItemsSource = rows;
        if (rows.Length == 0) return;
        OverviewGrid.SelectedIndex = selected;
        OverviewGrid.ScrollIntoView(rows[selected]);
    }

    private void SelectPath(object sender, SelectionChangedEventArgs e)
    {
        if (PathPicker.SelectedIndex < 0) return;
        model.Select(PathPicker.SelectedIndex, keyValues);
        OverviewGrid.Items.SortDescriptions.Clear();
        foreach (var column in OverviewGrid.Columns) column.SortDirection = null;
        OverviewGrid.CanUserSortColumns = model.CanSort;
        if (PathPicker.SelectedIndex > 0) CycleSelected?.Invoke(PathPicker.SelectedIndex - 1);
        Headline.Text = model.Headline;
        EndWalk();
    }
}
