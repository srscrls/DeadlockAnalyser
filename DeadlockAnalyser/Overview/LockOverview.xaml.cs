using System.Windows.Controls;
using System.Windows;
using DeadlockAnalyser.Core.Caching;
using DeadlockAnalyser.Core.Cycles;
using DeadlockAnalyser.Core.DeadlockWalkthrough;
using DeadlockAnalyser.Core.Inspection;
using DeadlockAnalyser.Core.Interfaces;
using DeadlockAnalyser.Core.Models;
using DeadlockAnalyser.Core.Overview;
using DeadlockAnalyser.Core.Resources.Keys;
using DeadlockAnalyser.Core.Resources;
using DeadlockAnalyser.Core.Sources;
using DeadlockAnalyser.Shared.Dialogs;

namespace DeadlockAnalyser.Overview;

public partial class LockOverview : UserControl
{
    private GraphDetails? graph;
    private CycleList paths = new([], false);

    private readonly IDialogService dialogs;
    private readonly IKeyRecordReader keysReader;
    private readonly ISqlDefinitionReader definitionsReader;

    public LockOverview(IDialogService dialogs, IKeyRecordReader keysReader, ISqlDefinitionReader definitionsReader)
    {
        this.dialogs = dialogs;
        this.keysReader = keysReader;
        this.definitionsReader = definitionsReader;
        InitializeComponent();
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


    private static (string, int, string, string) CardKey(LockEntry entry) =>
        (entry.Link.Request.ProcessId, entry.Number, entry.Link.Role, entry.Mode);

    private sealed record StatementBadge(string Label, string Preview, string Sql);

    private readonly Dictionary<(string, int, string, string), StatementBadge> operations = [];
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
        badge.Content = badge.DataContext is LockEntry e ? operations.GetValueOrDefault(CardKey(e)) : null;
        badge.Visibility = badge.Content == null ? Visibility.Collapsed : Visibility.Visible;
    }

    internal void RememberStatement(LockEntry entry, StatementLock? match)
    {
        var key = CardKey(entry);
        if (match == null) operations.Remove(key);
        else operations[key] = new StatementBadge(match.Operation + (match.Inferred ? " · likely" : ""),
            System.Text.RegularExpressions.Regex.Replace(match.Sql.Trim(), @"\s+", " "), match.Sql);
        UpdateBadges();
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

    internal ResolutionCache Cache { get; private set; } = new();

    internal void BeginImport()
    {
        StopLookups();
        restored.Clear();
        Cache = originalCache = new();
    }

    private DeadlockGraph? capture;
    private CancellationTokenSource? lookup;
    private readonly Dictionary<int, KeyCandidate> keyValues = [];

    internal event Action<IReadOnlyDictionary<int, KeyCandidate>>? KeysChanged;

    internal void RememberRecordKey(int number, KeyCandidate value)
    {
        if (capture == null || keyValues.ContainsKey(number)) return;
        keyValues[number] = value;
        Cache.RememberKey(capture, KeyServer.Text.Trim(), number, value);
        RefreshCards();
        if (lookup != null) return;
        int total = capture.Resources.Count(r => r.Type == "keylock");
        ResolveKeys.IsEnabled = keyValues.Count < total;
        KeyStatus.Text = $"{keyValues.Count} of {total} current key candidates · historical values may differ";
    }

    private void ResetKeys()
    {
        lookup?.Cancel();
        lookup = null;
        keyValues.Clear();
        KeyStatus.ToolTip = null;
        KeyStatus.Text = "Current keys only · use the original server";
        ResolveKeys.Content = "Resolve keys";
        ResolveKeys.IsEnabled = true;
        KeyServer.IsEnabled = true;
    }

    private void ServerChanged(object sender, TextChangedEventArgs e)
    {
        StopProcedures();
        if (keyValues.Count > 0)
        {
            ResetKeys();
            RefreshCards();
        }
        else if (KeyStatus != null)
        {
            KeyStatus.Text = "Current keys only · use the original server";
            KeyStatus.ToolTip = null;
        }
        UpdateRefreshButton();
    }

    private void RefreshCards()
    {
        KeysChanged?.Invoke(keyValues);
        if (graph == null) return;
        var path = paths.Paths.ElementAtOrDefault(PathPicker.SelectedIndex - 1);
        var selected = (OverviewGrid.SelectedItem as LockRow)?.Worker;
        cycleRows = LockRow.Build(graph, path, keyValues);
        steps = path == null ? [] : WalkthroughStep.Build(cycleRows);
        if (position >= 0) ShowStep(position);
        else DisplayRows(cycleRows, Math.Max(0, Array.FindIndex(cycleRows, r => r.Worker == selected)));
    }

    internal void StopLookups()
    {
        ResetKeys();
        StopProcedures();
    }

    private bool useModal;

    private void OpenWalkthrough(object sender, RoutedEventArgs e)
    {
        if (graph == null || !useModal) return;
        if (dialogs.Walkthrough(Window.GetWindow(this), graph, paths, Math.Max(0, PathPicker.SelectedIndex - 1),
                keyValues, KeyServer.Text.Trim(), Cache, capture))
            RefreshStatements();
    }

    private void UpdateRefreshButton()
    {
        WalkthroughButton.IsEnabled = useModal && lookup == null && procedureLookup == null;
        RefreshResources.IsEnabled = capture != null && lookup == null && procedureLookup == null &&
            !string.IsNullOrWhiteSpace(KeyServer.Text);
    }

    private void RefreshSelected(object sender, RoutedEventArgs e)
    {
        if (capture == null || graph == null || !RefreshResources.IsEnabled) return;
        var procedures = graph.Processes.SelectMany(p => p.Process.Frames.Where(ProcedureAddress.Named).Select(f => ProcedureAddress.Address(p, f)));
        Cache.Invalidate(capture, KeyServer.Text.Trim(), procedures);
        StopLookups();
        RefreshCards();
        StartProcedures();
        if (capture.Resources.Any(r => r.Type == "keylock")) StartKeyLookup(automatic: false);
    }

    private void LookupKeys(object sender, RoutedEventArgs e) => StartKeyLookup(automatic: false);

    private async void StartKeyLookup(bool automatic)
    {
        if (lookup != null) { lookup.Cancel(); return; }
        if (capture is not { } source) return;
        var server = KeyServer.Text.Trim();
        if (server.Length == 0) { KeyStatus.Text = "Enter the original server."; return; }
        KeyStatus.ToolTip = null;
        using var operation = new CancellationTokenSource();
        lookup = operation;
        UpdateRefreshButton();
        KeyServer.IsEnabled = false;
        ResolveKeys.Content = "Cancel";
        var failures = new List<string>();
        int total = source.Resources.Count(r => r.Type == "keylock");
        try
        {
            if (automatic)
            {
                KeyStatus.Text = "Preparing current key lookup…";
                await Task.Delay(400, operation.Token);
            }
            for (int i = 0; i < source.Resources.Length; i++)
            {
                var resource = source.Resources[i];
                if (resource.Type != "keylock" || keyValues.ContainsKey(i+1)) continue;
                operation.Token.ThrowIfCancellationRequested();
                var target = ResourceLocator.From(source, resource);
                KeyStatus.Text = $"Resolving R{i+1} on {target.Database}…";
                try
                {
                    var result = await keysReader.ReadAsync(server, target.Database ?? "", source,
                        target, false, operation.Token, Cache.Mapping);
                    operation.Token.ThrowIfCancellationRequested();
                    if (result.Key != null)
                    {
                        keyValues[i+1] = result.Key;
                        Cache.RememberKey(source, server, i+1, result.Key);
                    }
                    else failures.Add($"R{i+1} · {result.Report}");
                }
                catch (Exception ex) when (ex is System.Data.Common.DbException or ArgumentException or InvalidOperationException or TimeoutException)
                {
                    failures.Add($"R{i+1} · {ex.Message}");
                }
            }
            operation.Token.ThrowIfCancellationRequested();
            RefreshCards();
            KeyStatus.Text = $"{keyValues.Count} of {total} current key candidates" +
                (failures.Count > 0 ? " · hover for skipped resources" : " · historical values may differ");
            if (failures.Count > 0) KeyStatus.ToolTip = string.Join("\n", failures);
        }
        catch (OperationCanceledException)
        {
            if (lookup == operation)
            {
                RefreshCards();
                KeyStatus.Text = "Lookup cancelled.";
            }
        }
        finally
        {
            if (lookup == operation)
            {
                lookup = null;
                UpdateRefreshButton();
                ResolveKeys.Content = "Resolve keys";
                ResolveKeys.IsEnabled = keyValues.Count < total;
                KeyServer.IsEnabled = true;
            }
        }
    }

    public void ShowGraph(GraphDetails? details, CycleList cycles, DeadlockGraph? source, string server, bool autoLoad = false)
    {
        StopLookups();
        capture = source;
        server = SelectTarget(source, server);
        KeyServer.Text = server;
        bool keys = source?.Resources.Any(r => r.Type == "keylock") == true;
        bool procedures = details?.Processes.Any(p => p.HasProcedure) == true;
        KeyTools.Visibility = keys || procedures || details?.Resources.Any(r => r.HasPage) == true ? Visibility.Visible : Visibility.Collapsed;
        ResolveKeys.Visibility = KeyStatus.Visibility = keys ? Visibility.Visible : Visibility.Collapsed;
        graph = details;
        paths = cycles;
        useModal = details != null && cycles.Paths.Count > 0 && WalkthroughSequence.SupportsModal(details);
        WalkthroughButton.Visibility = useModal ? Visibility.Visible : Visibility.Collapsed;
        StartButton.Visibility = useModal ? Visibility.Collapsed : Visibility.Visible;
        if (keys && source != null)
        {
            var saved = Cache.Keys(source, server.Trim());
            foreach (var item in saved) keyValues[item.Key] = item.Value;
            int total = source.Resources.Count(r => r.Type == "keylock");
            ResolveKeys.IsEnabled = saved.Count < total;
            if (saved.Count > 0)
                KeyStatus.Text = $"{saved.Count} of {total} cached key candidates · historical values may differ";
        }
        KeysChanged?.Invoke(keyValues);
        PathPicker.Items.Clear();
        PathPicker.Items.Add("All workers");
        int i = 0;
        foreach (var path in paths.Paths)
            PathPicker.Items.Add($"Cycle {++i} · {path.Length} workers");
        PathPicker.IsEnabled = i > 0;
        PathPicker.SelectedIndex = paths.Paths.Count == 1 && !paths.Truncated ? 1 : 0;
        UpdateRefreshButton();
        if (details != null) StartProcedures(cachedOnly: !autoLoad);
        if (autoLoad && keys && ResolveKeys.IsEnabled) StartKeyLookup(automatic: true);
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
        StartButton.IsEnabled = !useModal && paths.Paths.Count > 0;
        DisplayRows(cycleRows, 0);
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
        var path = paths.Paths.ElementAtOrDefault(PathPicker.SelectedIndex - 1);
        var rows = graph == null ? [] : LockRow.Build(graph, path, keyValues);
        OverviewGrid.Items.SortDescriptions.Clear();
        foreach (var column in OverviewGrid.Columns) column.SortDirection = null;
        OverviewGrid.CanUserSortColumns = path == null;
        cycleRows = rows;
        steps = path == null ? [] : WalkthroughStep.Build(rows);
        if (path != null) CycleSelected?.Invoke(PathPicker.SelectedIndex - 1);
        string prefix = rows.Any(r => r.Worker.IsVictim) ? "" : "No victim shown · ";
        Headline.Text = graph == null ? "Open a deadlock to see who is waiting for whom." :
            path == null ? $"{prefix}{rows.Length} workers     |     {paths.Paths.Count}{(paths.Truncated ? "+" : "")} {(paths.Paths.Count == 1 ? "cycle" : "cycles")}"
            : $"{prefix}Follow the rows down and back to the first worker";
        EndWalk();
    }
}
