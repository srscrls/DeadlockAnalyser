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
        string Summary(LockEntry entry)
        {
            var location = entry.KeyValue ?? entry.Location;
            if (!stack.Matches.TryGetValue(entry, out var match)) return location;
            var frame = stack.Sources[match.FrameIndex];
            int line = frame.Acquisitions.FirstOrDefault(a => a.Entry == entry)?.Line ??
                (frame.Match == StatementMatch.Captured && int.TryParse(frames[match.FrameIndex].Line, out int reported)
                    ? reported : 1 + frame.Text.AsSpan(0, frame.Start).Count('\n'));
            return $"{match.Operation} · Frame {match.FrameIndex + 1}, line {line} · {location}";
        }

        Reasons.ItemsSource = locks.Select(e => new
        {
            Title = $"{e.Reference} · {(e.Pending ? "Requested" : "Held")} · {e.Mode} · {e.Name}",
            Ink = e.Exchange ? Brushes.Indigo : e.Pending ? LockColors.RequestedText : LockColors.HeldText,
            Fill = e.Exchange ? Brushes.Lavender : e.Pending ? LockColors.Requested : LockColors.Held,
            Summary = Summary(e),
            Blocking = LockExplanation.Blocking(e),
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
            Note(string.IsNullOrEmpty(labels[i]) ? sql.Status : $"{labels[i]} · {sql.Status}", Brushes.SaddleBrown);
            foreach (var scope in sql.Scopes) Note(scope.Label, Brushes.DarkSlateBlue);
            var summaries = new WrapPanel();
            foreach (var (entry, match) in mapped)
                summaries.Children.Add(new TextBlock
                {
                    Text = $"{match.Operation} · {entry.Reference} {(entry.Pending ? "requested" : "held")} {entry.Mode}",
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
            var starts = RenderSource(sql, editor, mapped.Any(m => m.Key.Pending));
            if (texts[i] != null || sql.Acquisitions.Count > 0 || sql.Scopes.Count > 0)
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

    private static List<TextPointer> RenderSource(SqlInspection sql, RichTextBox SourceText, bool requestedStatement)
    {
        SourceText.Document.Blocks.Clear();
        var paragraph = new Paragraph { Margin = new Thickness(0) };
        SourceText.Document.Blocks.Add(paragraph);
        var starts = new List<TextPointer> { paragraph.ContentStart.GetPositionAtOffset(0, LogicalDirection.Backward)! };
        var cuts = sql.Hits.SelectMany(h => new[] { h.Offset, h.Offset + h.Length })
            .Concat(sql.Acquisitions.SelectMany(x => new[] { x.Start, x.End }))
            .Concat([0, sql.Start, sql.End, sql.Text.Length])
            .Where(x => x >= 0)
            // A highlight ending between CR and LF must not produce two line breaks.
            .Where(x => x == 0 || x == sql.Text.Length || sql.Text[x-1] != '\r' || sql.Text[x] != '\n')
            .Distinct().Order().ToArray();
        Run? first = null;
        for (int i = 1; i < cuts.Length; i++)
        {
            int a = cuts[i-1], b = cuts[i];
            foreach (var line in sql.Text.AsSpan(a, b - a).EnumerateLines())
            {
                int length = line.Length;
                if (length > 0) AddRun(a, a + length);
                a += length;
                if (a >= b) break;
                var newline = new LineBreak();
                paragraph.Inlines.Add(newline);
                starts.Add(newline.ElementEnd.GetPositionAtOffset(0, LogicalDirection.Backward)!);
                a += sql.Text[a] == '\r' && a + 1 < b && sql.Text[a + 1] == '\n' ? 2 : 1;
            }
        }

        void AddRun(int a, int b)
        {
            var run = new Run(sql.Text[a..b]);
            bool statement = a >= sql.Start && a < sql.End;
            if (statement) first ??= run;
            var hits = sql.Hits.Where(h => h.Offset <= a && a < h.Offset + h.Length).Select(h => h.Entry).ToArray();
            var acquisitions = sql.Acquisitions.Where(x => a >= x.Start && a < x.End).ToArray();
            var requested = statement && requestedStatement;
            if (acquisitions.Length > 0)
            {
                run.Background = LockColors.Held;
                run.Foreground = LockColors.HeldText;
                run.ToolTip = string.Join("\n", acquisitions.Select(x => x.Summary));
            }
            else if (requested)
            {
                run.Background = LockColors.Requested;
                run.Foreground = LockColors.RequestedText;
            }
            else if (statement && sql.Confirmed)
                run.Background = LockColors.Frame;

            if (hits.Length > 0)
            {
                run.FontWeight = FontWeights.Bold;
                run.ToolTip ??= string.Join("\n", hits.Select(e => $"{e.Reference} · {e.Mode} · {e.Name}"));
                if (statement || hits.Any(h => acquisitions.Any(x => x.Entry == h)))
                    run.TextDecorations = TextDecorations.Underline;
            }
            paragraph.Inlines.Add(run);
        }
        if (sql.Text.Length == 0) paragraph.Inlines.Add("No SQL captured for this frame.");
        SourceText.ScrollToHome();
        if (first != null) SourceText.Loaded += (_, _) =>
        {
            if (first.Parent == paragraph && paragraph.Parent == SourceText.Document)
                first.BringIntoView();
        };
        return starts;
    }
}
