using DeadlockAnalyser.Core;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace DeadlockAnalyser;

public partial class WalkthroughWindow : Window
{
    private readonly GraphDetails graph;
    private readonly CycleList cycles;
    private readonly IReadOnlyDictionary<int, string> keys;
    private readonly string server;
    private readonly ResolutionCache cache;
    private LockRow[] rows = [];
    private WalkthroughSequence sequence = null!;
    private readonly Dictionary<ProcessDetails, Task<StackInspection>> inspections = [];
    private readonly CancellationTokenSource lifetime = new();
    private int position;
    private int revision;
    internal bool SourceChanged { get; private set; }

    internal WalkthroughWindow(GraphDetails graph, CycleList cycles, int selected,
        IReadOnlyDictionary<int, string> keys, string server, ResolutionCache cache, DeadlockGraph? capture)
    {
        InitializeComponent();
        this.graph = graph;
        this.cycles = cycles;
        this.keys = keys;
        this.server = server;
        this.cache = cache;
        Width = Math.Min(Width, SystemParameters.WorkArea.Width);
        Height = Math.Min(Height, SystemParameters.WorkArea.Height);
        void FocusResource(LockEntry? entry)
        {
            First.Highlights.Focus(entry);
            Second.Highlights.Focus(entry);
        }
        First.LoadSql.Click += (_, _) => LoadSource(First);
        Second.LoadSql.Click += (_, _) => LoadSource(Second);
        First.ResourceHovered += FocusResource;
        Second.ResourceHovered += FocusResource;
        First.Cards.Margin = new Thickness(0, 0, 64, 0);
        Second.Cards.Margin = new Thickness(64, 0, 0, 0);
        if (capture != null)
        {
            void InspectResource(LockEntry entry)
            {
                Window dialog = entry.HasPage
                    ? new PageWindow(server, ResourceLocator.From(capture, entry.Resource.Resource))
                    : new RecordWindow(server, capture, entry);
                dialog.Owner = this;
                dialog.ShowDialog();
            }
            First.InspectResource += InspectResource;
            Second.InspectResource += InspectResource;
        }
        Cycles.ItemsSource = cycles.Paths.Select((p,i) => $"Cycle {i+1} · {p.Length} workers");
        Loaded += (_, _) => Cycles.SelectedIndex = selected;
        Closed += (_, _) => { revision++; lifetime.Cancel(); lifetime.Dispose(); };
    }

    private void ChangeCycle(object sender, SelectionChangedEventArgs e)
    {
        if (Cycles.SelectedIndex < 0) return;
        inspections.Clear();
        rows = LockRow.Build(graph, cycles.Paths[Cycles.SelectedIndex], keys);
        sequence = new(rows);
        Subtitle.Text = $"{rows[0].Worker.Database ?? "SQL Server"}   /   Reconstructed sequence" +
            (rows.Length > 2 ? " · Showing the active worker and its blocker" : "");
        Progress.Children.Clear();
        for (int i = 0; i < sequence.Count; i++)
        {
            int target = i;
            var button = new Button
            {
                Content = sequence.Label(i), Padding = new Thickness(6), FontSize = 13,
                BorderThickness = new Thickness(0, 4, 0, 0)
            };
            button.Click += (_, _) => Move(target);
            Progress.Children.Add(button);
        }
        Move(0);
    }

    private Task<StackInspection> Inspect(LockRow row)
    {
        if (inspections.TryGetValue(row.Worker, out var result)) return result;
        var process = row.Worker.Process;
        var frames = FrameSources.Frames(row.Worker);
        var sources = FrameSources.Resolve(cache, row.Worker, server);
        var definitions = sources.Select(s => s.Definition).ToArray();
        var locks = row.Held.Concat(row.Requested).ToArray();
        var (db, schema, name) = ProcedureReader.Address(row.Worker, frames[0]);
        var token = lifetime.Token;
        return inspections[row.Worker] = Task.Run(async () =>
        {
            var stack = new StackInspection(frames, definitions, locks, process.InputBuffer);
            if (sources[0].Kind != "SQL Server" || sources[0].Detail != $"{server} / {db}.{schema}.{name}" ||
                !locks.Any(e => e.Pending && !e.Exchange && !stack.Matches.ContainsKey(e))) return stack;
            try
            {
                var dependencies = await ProcedureReader.DependenciesAsync(server, db, schema, name, token);
                SqlDependency.Apply(stack, locks, dependencies);
            }
            catch (Exception ex) when (ex is Microsoft.Data.SqlClient.SqlException or InvalidOperationException or OperationCanceledException)
            {
                stack.Sources[0] = stack.Sources[0] with { Status = stack.Sources[0].Status + " Dependency metadata unavailable." };
            }
            return stack;
        });
    }

    private void LoadSource(WalkthroughPane pane)
    {
        var pair = sequence.Pair(position);
        var row = rows[pane == First ? pair.Left : pair.Right];
        if (!FrameSources.Choose(this, cache, row, server, pane.Frames.SelectedIndex)) return;
        SourceChanged = true;
        inspections.Remove(row.Worker);
        Move(position, preserveFrames: true);
    }

    private void Restart(object sender, RoutedEventArgs e) => Move(0);
    private void Back(object sender, RoutedEventArgs e) => Move(position - 1);
    private void Forward(object sender, RoutedEventArgs e) => Move((position + 1) % sequence.Count);
    private void Complete(object sender, RoutedEventArgs e) => Move(sequence.Outcome);

    private async void Move(int index, bool preserveFrames = false)
    {
        int request = ++revision;
        position = index;
        var (left, right) = sequence.Pair(index);
        bool final = index == sequence.Outcome;
        RestartButton.IsEnabled = Previous.IsEnabled = index > 0;
        CompleteButton.IsEnabled = !final;
        Next.Content = final ? "Replay" : "Next →";
        Counter.Text = $"Step {index+1} of {sequence.Count}";
        (Heading.Text, Detail.Text) = sequence.Explain(index);
        Detail.ToolTip = Detail.Text;
        Heading.Foreground = final && rows.Any(r => r.Worker.IsVictim) ? Brushes.Firebrick : Foreground;
        for (int i = 0; i < sequence.Count; i++)
        {
            var button = (Button)Progress.Children[i];
            button.FontWeight = i == index ? FontWeights.Bold : FontWeights.Normal;
            button.BorderBrush = i > index ? Brushes.LightGray : i == sequence.Outcome ? Heading.Foreground :
                sequence.Steps[i].Entry.Pending ? Brushes.DarkOrange : LockColors.HeldText;
            if (i == index) button.BringIntoView();
        }

        Confidence.Text = "Matching SQL…";
        First.Visibility = Second.Visibility = ToRight.Visibility = ToLeft.Visibility = Visibility.Hidden;
        var stacks = await Task.WhenAll(Inspect(rows[left]), Inspect(rows[right]));
        if (request != revision) return;
        var sources = stacks.SelectMany(s => s.Sources).ToArray();
        Confidence.Text = sources.Any(s => s.Match == StatementMatch.Unverified) ? "Some SQL unverified" :
            sources.Any(s => s.Match == StatementMatch.Partial) ? "Partial SQL matches" : "Reconstructed from report";
        void ShowPane(WalkthroughPane pane, int i, StackInspection stack)
        {
            pane.Visibility = Visibility.Visible;
            int previous = pane.Frames.SelectedIndex;
            pane.Sources = FrameSources.Resolve(cache, rows[i].Worker, server);
            pane.Display(rows[i], stack, sequence.Owner(i, index), sequence.Wait(i, index),
                sequence.IsVictim(i, index), rows[sequence.Blocker(i)].Session);
            if (preserveFrames) pane.Frames.SelectedIndex = previous;
        }
        ShowPane(First, left, stacks[0]);
        ShowPane(Second, right, stacks[1]);
        ToRight.Visibility = sequence.Wait(left, index) != null ? Visibility.Visible : Visibility.Hidden;
        ToLeft.Visibility = rows.Length == 2 && sequence.Wait(right, index) != null ? Visibility.Visible : Visibility.Hidden;
    }
}
