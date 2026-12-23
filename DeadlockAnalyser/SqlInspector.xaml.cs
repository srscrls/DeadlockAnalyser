using System.Windows;
using System.Windows.Documents;
using System.Windows.Controls;
using System.Windows.Media;
using DeadlockAnalyser.Core;
using Microsoft.Data.SqlClient;
using Frame = DeadlockAnalyser.Core.Frame;

namespace DeadlockAnalyser;

public partial class SqlInspector : Window
{
    internal ResolutionCache? Cache { get; init; }
    private readonly LockRow row;
    private readonly Frame[] frames;
    private readonly CancellationTokenSource closing = new();
    internal event Action<LockEntry, string, StatementLock?>? ProcedureExplanation;
    private int revision;

    private readonly List<Expander> panels = [];
    private readonly string?[] definitions;
    private readonly string[] labels;
    private readonly LockEntry[] locks;
    private readonly bool loadOnOpen;
    private int selected;

    public SqlInspector(LockRow worker, string server, int? procedureFrame = null)
    {
        InitializeComponent();
        row = worker;
        Heading.Text = $"{worker.Session}   ·   SQL and lock inspection";
        Server.Text = server;
        var process = worker.Worker.Process;
        frames = process.Frames.Append(new Frame(null, null, process.InputBuffer ?? "")).ToArray();
        definitions = new string?[frames.Length];
        labels = new string[frames.Length];
        locks = worker.Held.Concat(worker.Requested).ToArray();
        loadOnOpen = procedureFrame.HasValue;
        for (int i = 0; i < frames.Length; i++)
        {
            int index = i;
            var panel = new Expander
            {
                IsExpanded = i == 0, Background = Brushes.White, Padding = new Thickness(8),
                Margin = new Thickness(0, 0, 0, 6), HorizontalContentAlignment = HorizontalAlignment.Stretch
            };
            panel.Expanded += (_, _) => Select(index);
            panel.PreviewMouseDown += (_, _) => { if (selected != index) Select(index); };
            panels.Add(panel);
            Frames.Children.Add(panel);
        }
        Select(0);
        Loaded += async (_, _) => await LoadStack();
        Closed += (_, _) => { revision++; closing.Cancel(); };
    }

    private void Select(int index)
    {
        selected = index;
        var frame = frames[index];
        var (db, schema, name) = ProcedureReader.Address(row.Worker, frame with { Procedure = frame.Procedure ?? "" });
        Procedure.Text = ProcedureReader.Named(frame) ? name : "";
        Schema.Text = schema;
        Database.Text = db;
        LoadDefinition.Content = $"Load definition · {index + 1}";
        foreach (var panel in panels)
            panel.BorderBrush = panel == panels[index] ? Brushes.SteelBlue : Brushes.LightGray;
    }

    private void ToggleFrames(object sender, RoutedEventArgs e)
    {
        int old = selected;
        foreach (var panel in panels) panel.IsExpanded = sender == ExpandAll;
        Select(old);
    }

    private void Busy(bool busy)
    {
        ConnectionFields.IsEnabled = Original.IsEnabled = !busy;
        if (busy) Notice.Text = "Matching call stack…";
    }

    private async Task LoadStack()
    {
        Busy(true);
        try
        {
            var server = Server.Text.Trim();
            for (int i = 0; i < frames.Length; i++)
            {
                if (!ProcedureReader.Named(frames[i])) continue;
                var (db, schema, name) = ProcedureReader.Address(row.Worker, frames[i]);
                definitions[i] = Cache?.Definition(server, db, schema, name);
                if (definitions[i] != null) labels[i] = "Cached definition";
                else if (loadOnOpen) await Read(i, server, db, schema, name);
            }
            await Display(loadOnOpen);
        }
        catch (OperationCanceledException) { }
        finally { Busy(false); }
    }

    private async Task Read(int index, string server, string db, string schema, string name)
    {
        try
        {
            var text = await ProcedureReader.ReadAsync(server, db, schema, name, closing.Token);
            closing.Token.ThrowIfCancellationRequested();
            Cache?.Remember(server, db, schema, name, text);
            definitions[index] = text;
            labels[index] = "Current definition";
        }
        catch (Exception ex) when (ex is SqlException or ArgumentException or InvalidOperationException or TimeoutException)
        {
            definitions[index] = null;
            labels[index] = ex.Message;
        }
    }

    private async void ShowOriginal(object sender, RoutedEventArgs e)
    {
        panels[selected].IsExpanded = true;
        definitions[selected] = null;
        labels[selected] = "";
        await Display(false);
    }

    private async void Fetch(object sender, RoutedEventArgs e)
    {
        Busy(true);
        try
        {
            panels[selected].IsExpanded = true;
            await Read(selected, Server.Text.Trim(), Database.Text.Trim(), Schema.Text.Trim(), Procedure.Text.Trim());
            await Display(false);
        }
        catch (OperationCanceledException) { }
        finally { Busy(false); }
    }

    private async Task Display(bool publish)
    {
        int current = ++revision;
        var texts = definitions.ToArray();
        var stack = await Task.Run(() => new StackInspection(frames, texts, locks, row.Worker.Process.InputBuffer));
        if (current != revision) return;
        Notice.Text = "Frame 1 is innermost. Select a frame to change the definition lookup above.";
        Advice.Text = LockExplanation.Advice(row);
        Reasons.ItemsSource = locks.Select(e => new
        {
            Title = $"{e.Reference} · {(e.Pending ? "Requested" : "Held")} · {e.Mode} · {e.Name}",
            Detail = LockExplanation.Evidence(e),
            Explanation = stack.Explain(e)
        }).ToArray();
        if (publish)
            foreach (var entry in locks) ProcedureExplanation?.Invoke(entry, stack.Explain(entry), stack.Matches.GetValueOrDefault(entry));
        for (int i = 0; i < frames.Length; i++)
        {
            var frame = frames[i];
            bool input = i == frames.Length - 1;
            var sql = stack.Sources[i];
            if (input && i > 0) sql = sql with { Start = -1, End = -1 };
            string title = input ? "Input buffer" : $"{frame.Procedure ?? "Ad hoc"} · line {frame.Line ?? "?"}";
            var mapped = stack.Matches.Where(m => m.Value.FrameIndex == i)
                .Select(m => $"{m.Value.Operation} · {m.Key.Reference} {(m.Key.Pending ? "requested" : "held")} {m.Key.Mode}");
            var body = new StackPanel();
            void Note(string text, Brush color) => body.Children.Add(new TextBlock
            {
                Text = text, TextWrapping = TextWrapping.Wrap, Foreground = color, Margin = new Thickness(4)
            });
            var header = $"Frame {i+1} · {title}" + (i == 0 && !input ? " · Executing" : "");
            if (sql.Scopes.Count > 0) header += " · Transaction scope";
            if (!input && i > 0 && sql.Operation == "EXEC") header += $" · Calls frame {i}";
            if (sql.Acquisitions.Count > 0) header += " · Likely acquisition";
            panels[i].Header = new TextBlock { Text = header, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap };
            panels[i].BorderThickness = new Thickness(1);
            Note($"{labels[i]} {sql.Status}".Trim(), Brushes.SaddleBrown);
            foreach (var scope in sql.Scopes)
            {
                Note(scope.Label, Brushes.DarkSlateBlue);
                var label = (TextBlock)body.Children[body.Children.Count - 1];
                label.Background = Brushes.Lavender;
                label.Padding = new Thickness(6, 4, 6, 4);
            }
            foreach (var summary in mapped) Note(summary, Brushes.Teal);
            var editor = new RichTextBox
            {
                IsReadOnly = true, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                FontFamily = new FontFamily("Consolas"), FontSize = 14, MaxHeight = 320,
                MinHeight = 64, Padding = new Thickness(6), BorderBrush = Brushes.MediumPurple,
                BorderThickness = new Thickness(sql.Scopes.Count > 0 ? 3 : 0, 0, 0, 0)
            };
            body.Children.Add(editor);
            panels[i].Content = body;
            RenderSource(sql, editor);
        }
    }

    private void RenderSource(SqlInspection sql, RichTextBox SourceText)
    {
        var paragraph = new Paragraph();
        var cuts = sql.Hits.SelectMany(h => new[] { h.Offset, h.Offset + h.Length })
            .Concat(sql.Acquisitions.SelectMany(x => new[] { x.Start, x.End }))
            .Concat(sql.Scopes.SelectMany(x => new[] { x.Start, x.End }))
            .Concat([0, sql.Start, sql.End, sql.Text.Length]).Where(x => x >= 0).Distinct().Order().ToArray();
        Run? first = null;
        for (int i = 1; i < cuts.Length; i++)
        {
            int a = cuts[i-1], b = cuts[i];
            var run = new Run(sql.Text[a..b]);
            bool statement = a >= sql.Start && a < sql.End;
            if (statement) first ??= run;
            var hits = sql.Hits.Where(h => h.Offset <= a && a < h.Offset + h.Length).Select(h => h.Entry).ToArray();
            var acquisitions = sql.Acquisitions.Where(x => a >= x.Start && a < x.End).ToArray();
            if (acquisitions.Length > 0)
            {
                run.Background = Brushes.PaleGreen;
                run.ToolTip = string.Join("\n", acquisitions.Select(x => x.Summary));
                if (hits.Any(h => acquisitions.Any(x => x.Entry == h)))
                {
                    run.FontWeight = FontWeights.Bold;
                    run.TextDecorations = TextDecorations.Underline;
                }
            }
            else if (hits.Length > 0)
            {
                run.Background = hits.All(e => e.Pending) ? Brushes.PeachPuff :
                    hits.All(e => !e.Pending) ? Brushes.PaleTurquoise : Brushes.Thistle;
                run.FontWeight = FontWeights.Bold;
                run.ToolTip = string.Join("\n", hits.Select(e => $"{e.Reference} · {e.Mode} · {e.Name}"));
                if (statement) run.TextDecorations = TextDecorations.Underline;
            }
            else if (statement) run.Background = sql.Match switch
            {
                StatementMatch.Partial => Brushes.LightSkyBlue,
                StatementMatch.Unverified => Brushes.Gainsboro,
                _ => Brushes.PaleGoldenrod
            };
            else if (sql.Scopes.Any(scope => a >= scope.Start && a < scope.End))
                run.Background = Brushes.Lavender;
            paragraph.Inlines.Add(run);
        }
        if (sql.Text.Length == 0) paragraph.Inlines.Add("No SQL captured for this frame.");
        SourceText.Document.Blocks.Add(paragraph);
        SourceText.ScrollToHome();
        if (first != null) SourceText.Loaded += (_, _) =>
        {
            if (first.Parent == paragraph && paragraph.Parent == SourceText.Document)
                first.BringIntoView();
        };
    }
}
