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

    private void OpenPage(object sender, RoutedEventArgs e)
    {
        if (capture == null || sender is not Button { DataContext: LockEntry { HasPage: true } entry }) return;
        var target = ResourceLocator.From(capture, entry.Resource.Resource);
        new PageWindow(KeyServer.Text.Trim(), target) { Owner = Window.GetWindow(this) }.ShowDialog();
    }

    private void OpenRecord(object sender, RoutedEventArgs e)
    {
        if (capture == null || sender is not Button { DataContext: LockEntry entry } ||
            entry.KeyValue == null || entry.KeyValue != keyValues.GetValueOrDefault(entry.Number)) return;
        new RecordWindow(KeyServer.Text.Trim(), capture, entry) { Owner = Window.GetWindow(this) }.ShowDialog();
    }

    private void OpenProcedure(object sender, RoutedEventArgs e)
    {
        if (sender is Button { DataContext: LockRow row } && row.Worker.HasProcedure &&
            Window.GetWindow(this) is MainWindow main)
            main.InspectWorker(row.Worker, row.Worker.ProcedureFrameIndex, KeyServer.Text.Trim());
    }

    private readonly Dictionary<(string Process, int Resource, string Role, string Mode), string> explanations = [];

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

    internal void RememberExplanation(LockEntry entry, string explanation, StatementLock? match)
    {
        var key = CardKey(entry);
        explanations[key] = explanation;
        if (match == null) operations.Remove(key);
        else operations[key] = new StatementBadge(match.Operation + (match.Inferred ? " · likely" : ""),
            System.Text.RegularExpressions.Regex.Replace(match.Sql.Trim(), @"\s+", " "), match.Sql);
        UpdateBadges();
    }

    private async void ShowExplanation(object sender, RoutedEventArgs args)
    {
        if (sender is not ToolTip { PlacementTarget: FrameworkElement { DataContext: LockEntry entry } } tip)
            return;

        var body = new StackPanel();
        tip.Content = body;
        void Add(string text, bool heading = false) => body.Children.Add(new TextBlock
        {
            Text = text, TextWrapping = TextWrapping.Wrap,
            FontWeight = heading ? FontWeights.SemiBold : FontWeights.Normal,
            Margin = new Thickness(0, heading ? 0 : 6, 0, 0)
        });

        Add($"{entry.Reference} · {(entry.Pending ? "Requested" : "Held")} · {entry.Mode} · {entry.Name}", true);
        Add(LockExplanation.Evidence(entry));
        pendingProcedures.TryGetValue(entry.Link.Request.ProcessId, out var pending);
        if (!explanations.TryGetValue(CardKey(entry), out var reason))
        {
            var process = entry.Link.Participant?.Process;
            var frame = process?.Frames.FirstOrDefault() ?? new DeadlockAnalyser.Core.Frame(null, null, process?.InputBuffer ?? "");
            reason = await Task.Run(() => SqlInspection.Create(frame, null, [entry]).Explain(entry));
            if (!tip.IsOpen || tip.Content != body || tip.PlacementTarget is not FrameworkElement target ||
                !ReferenceEquals(target.DataContext, entry)) return;
            explanations.TryAdd(CardKey(entry), reason);
        }
        var explanation = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0,6,0,0) };
        body.Children.Add(explanation);
        explanation.Text = explanations.GetValueOrDefault(CardKey(entry), reason);
        if (pending != null) await pending;
        if (tip.Content == body)
            explanation.Text = explanations.GetValueOrDefault(CardKey(entry), reason);
        Add($"{entry.Resource.Resource.Type} · {entry.Resource.Resource.Id} · {entry.Link.Role} {entry.Link.Request.RequestType}");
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
        Cache = new();
    }

    private DeadlockGraph? capture;
    private CancellationTokenSource? lookup;
    private readonly Dictionary<int, string> keyValues = [];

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

    private void ServerChanged(object sender, RoutedEventArgs e)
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

    private void UpdateRefreshButton() =>
        RefreshResources.IsEnabled = capture != null && lookup == null && procedureLookup == null &&
            !string.IsNullOrWhiteSpace(KeyServer.Text);

    private void RefreshSelected(object sender, RoutedEventArgs e)
    {
        if (capture == null || graph == null || !RefreshResources.IsEnabled) return;
        var procedures = graph.Processes.SelectMany(p => p.Process.Frames.Where(ProcedureReader.Named).Select(f => ProcedureReader.Address(p, f)));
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
                    var result = await KeyRecordReader.ReadAsync(server, target.Database ?? "", source,
                        target, false, operation.Token);
                    operation.Token.ThrowIfCancellationRequested();
                    if (result.Key != null)
                    {
                        keyValues[i+1] = result.Key;
                        Cache.RememberKey(source, server, i+1, result.Key);
                    }
                    else failures.Add($"R{i+1} · {result.Report}");
                }
                catch (Exception ex) when (ex is Microsoft.Data.SqlClient.SqlException or ArgumentException or InvalidOperationException or TimeoutException)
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
        KeyServer.Text = server;
        bool keys = source?.Resources.Any(r => r.Type == "keylock") == true;
        bool procedures = details?.Processes.Any(p => p.HasProcedure) == true;
        KeyTools.Visibility = keys || procedures ? Visibility.Visible : Visibility.Collapsed;
        ResolveKeys.Visibility = KeyStatus.Visibility = keys ? Visibility.Visible : Visibility.Collapsed;
        LoadProcedures.Visibility = procedures ? Visibility.Visible : Visibility.Collapsed;
        graph = details;
        paths = cycles;
        if (keys && source != null)
        {
            var saved = Cache.Keys(source, server.Trim());
            foreach (var item in saved) keyValues[item.Key] = item.Value;
            int total = source.Resources.Count(r => r.Type == "keylock");
            ResolveKeys.IsEnabled = saved.Count < total;
            if (saved.Count > 0)
                KeyStatus.Text = $"{saved.Count} of {total} cached key candidates · historical values may differ";
        }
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
        StartButton.IsEnabled = paths.Paths.Count > 0;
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
