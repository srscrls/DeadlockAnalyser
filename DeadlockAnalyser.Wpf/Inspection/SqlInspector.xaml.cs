using DeadlockAnalyser.ViewModels.Sources;
using DeadlockAnalyser.ViewModels.Inspection;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows;
using DeadlockAnalyser.Core.Caching;
using DeadlockAnalyser.Core.Inspection;
using DeadlockAnalyser.Core.Interfaces;
using DeadlockAnalyser.Core.Models;
using DeadlockAnalyser.Core.Overview;
using DeadlockAnalyser.Core.Sources;
using DeadlockAnalyser.Shared.Dialogs;
using DeadlockAnalyser.Shared.SqlRendering;
using DeadlockAnalyser.Shared;
using DeadlockAnalyser.Sources;
using Frame = DeadlockAnalyser.Core.Models.Frame;

namespace DeadlockAnalyser.Inspection;

public partial class SqlInspector : Window
{
    private readonly ResolutionCache cache;
    private readonly LockRow row;
    private readonly string server;
    private readonly Frame[] frames;
    private readonly InspectionService inspections;
    private readonly List<Expander> panels = [];
    private readonly LockEntry[] locks;
    private int selected;
    private StackInspection? inspection;
    private SqlSource[] sources = [];
    internal bool SourceChanged { get; private set; }

    private readonly IDialogService dialogs;

    public SqlInspector(IDialogService dialogs, ISqlDependencyReader dependencies, LockRow worker, string server, int? procedureFrame = null, ResolutionCache? cache = null)
    {
        this.dialogs = dialogs;
        this.cache = cache ?? new();
        inspections = new(dependencies, this.cache, server);
        InitializeComponent();
        row = worker;
        this.server = server;
        Heading.Text = $"{worker.Session}   ·   SQL and lock inspection";
        frames = FrameSources.Frames(worker.Worker);
        locks = [.. worker.Held, .. worker.Requested];
        for (int i = 0; i < frames.Length; i++)
        {
            int index = i;
            var panel = new Expander
            {
                IsExpanded = i == (procedureFrame ?? 0), Background = Brushes.White, Padding = new Thickness(8),
                Margin = new Thickness(0, 0, 0, 6), HorizontalContentAlignment = HorizontalAlignment.Stretch
            };
            panel.Expanded += (_, _) => Select(index);
            panel.PreviewMouseDown += (_, _) => Select(index);
            panels.Add(panel);
            Frames.Children.Add(panel);
        }
        FramePicker.ItemsSource = frames.Select((_,i) => $"Frame {i+1} · {FrameSources.Name(row.Worker, i)}");
        FramePicker.SelectionChanged += (_, _) =>
        {
            if (FramePicker.SelectedIndex < 0 || selected == FramePicker.SelectedIndex) return;
            Select(FramePicker.SelectedIndex);
            panels[selected].IsExpanded = true;
            panels[selected].BringIntoView();
        };
        Select(procedureFrame ?? 0);
        Loaded += async (_, _) => await Display();
        Closed += (_, _) => inspections.Dispose();
    }

    private void Select(int index)
    {
        selected = index;
        FramePicker.SelectedIndex = index;
        foreach (var panel in panels)
            panel.BorderBrush = panel == panels[index] ? Brushes.SteelBlue : Brushes.LightGray;
        if (inspection != null) FrameSourceControls.Show(SourceBar, sources[index], inspection.Sources[index]);
    }

    private void ToggleFrames(object sender, RoutedEventArgs e)
    {
        int old = selected;
        foreach (var panel in panels) panel.IsExpanded = sender == ExpandAll;
        Select(old);
    }

    private async void LoadSource(object sender, RoutedEventArgs e)
    {
        if (!FrameSourceControls.Choose(dialogs, this, cache, row, server, selected, inspection?.DependencyOptions)) return;
        SourceChanged = true;
        inspections.Invalidate(row);
        panels[selected].IsExpanded = true;
        await Display();
    }

    private readonly SqlHighlights highlights = new();

    private void FocusResource(object sender, System.Windows.Input.MouseEventArgs e) =>
        highlights.Focus(((Border)sender).Tag as LockEntry);

    private void ClearResource(object sender, System.Windows.Input.MouseEventArgs e) => highlights.Focus(null);

    private void ExpandLockDetails(object sender, RoutedEventArgs e)
    {
        if (sender is not Expander { Tag: LockEntry entry, Content: null } panel || inspection == null) return;
        var frame = inspection.Matches.TryGetValue(entry, out var match)
            ? FrameSources.Name(row.Worker, match.FrameIndex) : "";
        panel.Content = new LockDetailsPanel(entry, inspection, frame);
    }

    private async Task Display()
    {
        LoadSql.IsEnabled = false;
        InspectionResult[]? results;
        try
        {
            results = await inspections.InspectAsync(row);
        }
        catch (Exception ex)
        {
            // A failed replacement must not leave the previous definition or reasons on screen.
            inspection = null;
            highlights.Clear();
            SourceBar.Children.Clear();
            Reasons.ItemsSource = null;
            foreach (var panel in panels) panel.Content = panel.Header = null;
            Advice.Text = $"Unable to inspect SQL. {ex.Message}";
            LoadSql.IsEnabled = true;
            return;
        }
        if (results == null) return;
        var result = results[0];
        sources = result.Sources;
        var stack = result.Stack;
        inspection = stack;
        LoadSql.IsEnabled = true;
        Select(selected);
        Advice.Text = LockExplanation.Advice(row);
        string Summary(LockEntry entry)
        {
            if (!stack.Matches.TryGetValue(entry, out var match)) return "No matching SQL statement";
            var frame = stack.Sources[match.FrameIndex];
            var line = frame.StatementLine(entry)?.ToString() ?? "?";
            return $"{match.Operation} · Frame {match.FrameIndex + 1}, line {line}{(match.Inferred ? " · Likely" : "")}";
        }

        highlights.Clear();
        Reasons.ItemsSource = locks.Select(e => new
        {
            Entry = e,
            Title = e.InspectionTitle,
            Ink = e.Exchange ? Brushes.Indigo : e.Pending ? LockColors.RequestedText : LockColors.HeldText,
            Fill = e.Exchange ? Brushes.Lavender : e.Pending ? LockColors.Requested : LockColors.Held,
            Summary = e.Exchange ? "Parallel exchange" : Summary(e) +
                (e.Resource.Resource is { Type: "keylock", IndexName: { } index, ObjectName: { } name } &&
                 locks.Any(other => other.Resource.Resource.ObjectName == name &&
                     other.Resource.Resource.IndexName is { } otherIndex && otherIndex != index)
                    ? $"\n{e.Resource.Table} · {index}" : "")
        }).ToArray();
        for (int i = 0; i < frames.Length; i++)
        {
            var frame = frames[i];
            bool input = i == frames.Length - 1;
            var sql = stack.Sources[i];
            if (input && i > 0 && sources[i].Definition == null) sql = sql with { Start = -1, End = -1 };
            string title = input ? "Input buffer" : $"{FrameSources.Name(row.Worker, i)} · line {frame.Line ?? "?"}";
            var mapped = stack.Matches.Where(m => m.Value.FrameIndex == i).ToArray();
            var body = new StackPanel();
            void Note(string text, Brush color) => body.Children.Add(new TextBlock
            {
                Text = text, TextWrapping = TextWrapping.Wrap, Foreground = color, Margin = new Thickness(4)
            });
            var header = $"Frame {i+1} · {title}" + (i == 0 && !input ? " · Executing" : "");
            var flags = new List<string>();
            if (sql.Scopes.Count > 0) flags.Add("Transaction scope");
            if (!input && i > 0 && sql.Operation == "EXEC") header += $" · Calls frame {i}";
            if (sql.Acquisitions.Count > 0) flags.Add("Likely acquisition");
            if (flags.Count > 0) header += "\n" + string.Join(" · ", flags);
            panels[i].Header = new TextBlock { Text = header, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap };
            panels[i].BorderThickness = new Thickness(1);
            Note($"{sources[i].Kind} · {sql.Status}", Brushes.SaddleBrown);
            foreach (var scope in sql.Scopes) Note(scope.Label, Brushes.DarkSlateBlue);
            var summaries = new WrapPanel();
            foreach (var (entry, match) in mapped)
                summaries.Children.Add(new TextBlock
                {
                    Text = $"{match.Operation} · {entry.InspectionTitle}", TextWrapping = TextWrapping.Wrap,
                    Foreground = entry.Pending ? LockColors.RequestedText : LockColors.HeldText,
                    FontWeight = FontWeights.SemiBold, Margin = new Thickness(4, 4, 18, 6)
                });
            body.Children.Add(summaries);
            var editor = new RichTextBox
            {
                IsReadOnly = true, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                FontFamily = new FontFamily("Consolas"), FontSize = 14, MaxHeight = 320,
                MinHeight = 64, Padding = new Thickness(6), BorderThickness = new Thickness(0)
            };
            var requests = mapped.Where(m => m.Key.Pending).Select(m => m.Key).ToArray();
            var starts = SqlSourceRenderer.Render(sql, editor, highlights, requests);
            if (sources[i].Definition != null || sql.Acquisitions.Count > 0 || sql.Scopes.Count > 0)
            {
                var source = new DockPanel();
                source.Children.Add(new SqlLineNumbers(editor, starts, sql));
                source.Children.Add(editor);
                body.Children.Add(source);
            }
            else body.Children.Add(editor);
            panels[i].Content = body;
        }
    }
}
