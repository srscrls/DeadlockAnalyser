using System.Windows;
using System.Windows.Documents;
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
    internal event Action<LockEntry, string>? ProcedureExplanation;
    private int revision;

    public SqlInspector(LockRow worker, string server, int? procedureFrame = null)
    {
        InitializeComponent();
        row = worker;
        Heading.Text = $"{worker.Session}   ·   SQL and lock inspection";
        Server.Text = server;
        var process = worker.Worker.Process;
        frames = process.Frames.Append(new Frame(null, null, process.InputBuffer ?? "")).ToArray();
        Frames.ItemsSource = frames.Select((f,i) => i == frames.Length - 1 ? "Input buffer" :
            $"Frame {i+1} · {f.Procedure ?? "Ad hoc"} · line {f.Line ?? "?"}").ToArray();
        Frames.SelectedIndex = procedureFrame ?? 0;
        if (procedureFrame.HasValue) Loaded += Fetch;
        Closed += (_, _) => { revision++; closing.Cancel(); };
    }

    private async void ChangeFrame(object sender, RoutedEventArgs e)
    {
        if (Frames.SelectedIndex < 0) return;
        var frame = frames[Frames.SelectedIndex];
        var parts = (frame.Procedure ?? "").Split('.').Select(p => p.Trim('[',']','"')).Reverse().ToArray();
        Procedure.Text = parts[0] is "adhoc" or "unknown" ? "" : parts[0];
        Schema.Text = parts.ElementAtOrDefault(1) ?? "dbo";
        var db = parts.ElementAtOrDefault(2);
        var current = row.Worker.Process.Attributes.GetValueOrDefault("currentdbname");
        Database.Text = db == null || Guid.TryParse(db, out _) ? current ?? db ?? "" : db;
        await Display(null);
    }

    private async void ShowOriginal(object sender, RoutedEventArgs e) => await Display(null);

    private async void Fetch(object sender, RoutedEventArgs e)
    {
        ConnectionFields.IsEnabled = Frames.IsEnabled = Original.IsEnabled = false;
        revision++;
        Notice.Text = "Reading current definition…";
        var source = $"{Server.Text.Trim()} / {Database.Text.Trim()}.{Schema.Text.Trim()}.{Procedure.Text.Trim()}";
        try
        {
            var server = Server.Text.Trim();
            var db = Database.Text.Trim();
            var schema = Schema.Text.Trim();
            var name = Procedure.Text.Trim();
            var text = sender == this ? Cache?.Definition(server, db, schema, name) : null;
            if (text == null)
            {
                text = await ProcedureReader.ReadAsync(server, db, schema, name, closing.Token);
                if (closing.IsCancellationRequested) return;
                Cache?.Remember(server, db, schema, name, text);
            }
            else source += " (cached)";
            await Display(text, source, sender == this);
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) when (ex is SqlException or ArgumentException or InvalidOperationException or TimeoutException)
        {
            if (!closing.IsCancellationRequested)
            {
                await Display(null);
                Notice.Text = $"Showing captured SQL. {ex.Message}";
            }
        }
        finally { ConnectionFields.IsEnabled = Frames.IsEnabled = Original.IsEnabled = true; }
    }

    private async Task Display(string? definition, string source = "", bool initialLookup = false)
    {
        int current = ++revision;
        var frame = frames[Frames.SelectedIndex];
        var locks = row.Held.Concat(row.Requested).ToArray();
        SourceText.Document.Blocks.Clear();
        Reasons.ItemsSource = null;
        Notice.Text = "Matching SQL references…";
        var result = await Task.Run(() => SqlInspection.Create(frame, definition, locks));
        if (current != revision) return;
        Notice.Text = (source.Length > 0 ? source + " · " : "") + result.Status;
        if (result.Acquisitions.Count > 0)
            Notice.Text += "  " + string.Join(" · ", result.Acquisitions.Select(a =>
                $"Likely acquisition of {a.Entry.Reference} ({a.Entry.Mode}) on line {a.Line}."));
        Advice.Text = LockExplanation.Advice(row);
        Reasons.ItemsSource = locks.Select(e => new
        {
            Title = $"{e.Reference} · {(e.Pending ? "Requested" : "Held")} · {e.Mode} · {e.Name}",
            Detail = LockExplanation.Evidence(e),
            Explanation = result.Explain(e)
        }).ToArray();
        if (initialLookup)
            foreach (var entry in locks) ProcedureExplanation?.Invoke(entry, result.TooltipExplanation(entry));
        RenderSource(result);
    }

    private void RenderSource(SqlInspection sql)
    {
        var paragraph = new Paragraph();
        var cuts = sql.Hits.SelectMany(h => new[] { h.Offset, h.Offset + h.Length })
            .Concat(sql.Acquisitions.SelectMany(x => new[] { x.Start, x.End }))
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
            paragraph.Inlines.Add(run);
        }
        if (sql.Text.Length == 0) paragraph.Inlines.Add("No SQL captured for this frame.");
        SourceText.Document.Blocks.Add(paragraph);
        SourceText.ScrollToHome();
        if (first != null) Dispatcher.InvokeAsync(() =>
        {
            if (first.Parent == paragraph && paragraph.Parent == SourceText.Document)
                first.BringIntoView();
        });
    }
}
