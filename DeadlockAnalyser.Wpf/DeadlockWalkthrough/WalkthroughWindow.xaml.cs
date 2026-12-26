using DeadlockAnalyser.ViewModels.Inspection;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows;
using DeadlockAnalyser.Core.Caching;
using DeadlockAnalyser.Core.Cycles;
using DeadlockAnalyser.Core.DeadlockWalkthrough;
using DeadlockAnalyser.Core.Inspection;
using DeadlockAnalyser.Core.Interfaces;
using DeadlockAnalyser.Core.Models;
using DeadlockAnalyser.Core.Overview;
using DeadlockAnalyser.Core.Resources.Keys;
using DeadlockAnalyser.Shared.Dialogs;
using DeadlockAnalyser.Shared;
using DeadlockAnalyser.Sources;

namespace DeadlockAnalyser.DeadlockWalkthrough;

public partial class WalkthroughWindow : Window
{
    private readonly GraphDetails graph;
    private readonly CycleList cycles;
    private readonly IReadOnlyDictionary<int, KeyCandidate> keys;
    private readonly string server;
    private readonly ResolutionCache cache;
    private LockRow[] rows = [];
    private WalkthroughSequence sequence = null!;
    private readonly InspectionService inspections;
    private int position;
    internal bool SourceChanged { get; private set; }

    private readonly IDialogService dialogs;

    internal WalkthroughWindow(IDialogService dialogs, ISqlDependencyReader dependencies, GraphDetails graph, CycleList cycles, int selected,
        IReadOnlyDictionary<int, KeyCandidate> keys, string server, ResolutionCache cache, DeadlockGraph? capture)
    {
        this.dialogs = dialogs;
        inspections = new(dependencies, cache, server);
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
                dialogs.InspectResource(this, server, capture, entry.Resource, entry.Candidate, cache.Mapping);
            }
            First.InspectResource += InspectResource;
            Second.InspectResource += InspectResource;
        }
        Cycles.ItemsSource = cycles.Paths.Select((p,i) => $"Cycle {i+1} · {p.Length} workers");
        Loaded += (_, _) => Cycles.SelectedIndex = selected;
        Closed += (_, _) => inspections.Dispose();
    }

    private void ChangeCycle(object sender, SelectionChangedEventArgs e)
    {
        if (Cycles.SelectedIndex < 0) return;
        inspections.Reset();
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

    private void LoadSource(WalkthroughPane pane)
    {
        var pair = sequence.Pair(position);
        var row = rows[pane == First ? pair.Left : pair.Right];
        if (!FrameSourceControls.Choose(dialogs, this, cache, row, server, pane.Frames.SelectedIndex, pane.Options)) return;
        SourceChanged = true;
        inspections.Invalidate(row);
        Move(position, preserveFrames: true);
    }

    private void Restart(object sender, RoutedEventArgs e) => Move(0);
    private void Back(object sender, RoutedEventArgs e) => Move(position - 1);
    private void Forward(object sender, RoutedEventArgs e) => Move((position + 1) % sequence.Count);
    private void Complete(object sender, RoutedEventArgs e) => Move(sequence.Outcome);

    private async void Move(int index, bool preserveFrames = false)
    {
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
        InspectionResult[]? results;
        try
        {
            results = await inspections.InspectAsync(rows[left], rows[right]);
        }
        catch (Exception ex)
        {
            Confidence.Text = $"Unable to inspect SQL. {ex.Message}";
            return;
        }
        if (results == null) return;
        var sources = results.SelectMany(r => r.Stack.Sources).ToArray();
        Confidence.Text = sources.Any(s => s.Match == StatementMatch.Unverified) ? "Some SQL unverified" :
            sources.Any(s => s.Match == StatementMatch.Partial) ? "Partial SQL matches" : "Reconstructed from report";
        void ShowPane(WalkthroughPane pane, int i, InspectionResult result)
        {
            pane.Visibility = Visibility.Visible;
            int previous = pane.Frames.SelectedIndex;
            pane.Sources = result.Sources;
            pane.Display(rows[i], result.Stack, sequence.Owner(i, index), sequence.Wait(i, index),
                sequence.IsVictim(i, index), rows[sequence.Blocker(i)].Session);
            if (preserveFrames) pane.Frames.SelectedIndex = previous;
        }
        ShowPane(First, left, results[0]);
        ShowPane(Second, right, results[1]);
        ToRight.Visibility = sequence.Wait(left, index) != null ? Visibility.Visible : Visibility.Hidden;
        ToLeft.Visibility = rows.Length == 2 && sequence.Wait(right, index) != null ? Visibility.Visible : Visibility.Hidden;
    }
}
