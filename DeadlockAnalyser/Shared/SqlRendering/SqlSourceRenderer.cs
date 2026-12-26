using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows;
using DeadlockAnalyser.Core.Inspection;
using DeadlockAnalyser.Core.Models;
using DeadlockAnalyser.Core.Overview;

namespace DeadlockAnalyser.Shared.SqlRendering;

internal static class SqlSourceRenderer
{
    internal static List<TextPointer> Render(SqlInspection sql, RichTextBox SourceText, SqlHighlights highlights, LockEntry[] requests, int? focus = null, bool preview = false)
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
        Run? resource = null;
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
            if (focus == null && statement) first ??= run;
            var hits = sql.Hits.Where(h => h.Offset <= a && a < h.Offset + h.Length).Select(h => h.Entry).ToArray();
            var acquisitions = sql.Acquisitions.Where(x => a >= x.Start && a < x.End).ToArray();
            var requested = statement && requests.Length > 0;
            if (acquisitions.Length > 0 && !requested)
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
            else if (statement && (sql.Confirmed || preview && sql.Match == StatementMatch.Partial))
                run.Background = LockColors.Frame;

            if (hits.Length > 0)
            {
                run.FontWeight = FontWeights.Bold;
                run.ToolTip ??= string.Join("\n", hits.Select(e => $"{e.Reference} · {e.Mode} · {e.Name}"));
            }
            if (focus >= 0 && a >= focus && (requested || acquisitions.Length > 0))
            {
                run.FontWeight = FontWeights.Bold;
                first ??= run;
                if (hits.Length > 0) resource ??= run;
            }
            paragraph.Inlines.Add(run);
            var matches = hits.Where(h => (requested && requests.Contains(h)) ||
                acquisitions.Any(x => x.Entry == h)).ToArray();
            highlights.Add(run, matches);
            if (focus == null && statement && matches.Length > 0) resource ??= run;
        }
        if (sql.Text.Length == 0) paragraph.Inlines.Add("No SQL captured for this frame.");
        SourceText.ScrollToHome();
        first = resource ?? first;
        if (first != null) SourceText.Loaded += (_, _) =>
        {
            if (first.Parent == paragraph && paragraph.Parent == SourceText.Document)
                first.BringIntoView();
        };
        return starts;
    }
}
