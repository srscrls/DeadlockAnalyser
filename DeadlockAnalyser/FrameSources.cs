using DeadlockAnalyser.Core;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Frame = DeadlockAnalyser.Core.Frame;

namespace DeadlockAnalyser;

internal static class FrameSources
{
    internal static Frame[] Frames(ProcessDetails worker) =>
        [.. worker.Process.Frames, new Frame(null, null, worker.Process.InputBuffer ?? "")];

    internal static string Name(ProcessDetails worker, int index) =>
        index < worker.Process.Frames.Length
            ? LockRow.ShortName(worker.Process.Frames[index].Procedure ?? "Ad hoc")
            : "Input buffer";

    internal static SqlSource[] Resolve(ResolutionCache cache, ProcessDetails worker, string server) =>
        Frames(worker).Select((frame, index) =>
        {
            if (cache.SelectedSource(worker.Process, index) is { } selected) return selected;
            if (ProcedureReader.Named(frame))
            {
                var (db, schema, name) = ProcedureReader.Address(worker, frame);
                if (cache.Definition(server, db, schema, name) is { } definition)
                    return new SqlSource("SQL Server", definition, $"{server} / {db}.{schema}.{name}");
            }
            return SqlSource.Captured;
        }).ToArray();

    internal static bool Choose(Window owner, ResolutionCache cache, LockRow row, string server, int index)
    {
        var dialog = new SqlSourceWindow(row, server, index, Resolve(cache, row.Worker, server)[index]) { Owner = owner };
        if (dialog.ShowDialog() != true) return false;
        cache.SelectSource(row.Worker.Process, index, dialog.Selection);
        return true;
    }

    internal static string MatchLabel(StatementMatch match) => match switch
    {
        StatementMatch.Exact => "Exact match",
        StatementMatch.Partial => "Partial match",
        StatementMatch.Unverified => "No verified match",
        _ => "Captured SQL"
    };

    internal static void Show(DockPanel bar, SqlSource source, SqlInspection sql)
    {
        bar.Children.Clear();
        void Badge(string text, Brush fill, Brush ink) => bar.Children.Add(new Border
        {
            Background = fill, CornerRadius = new CornerRadius(4), Padding = new Thickness(8,3,8,3),
            Margin = new Thickness(0,0,8,0),
            Child = new TextBlock { Text = text, Foreground = ink, FontWeight = FontWeights.SemiBold }
        });
        Badge(source.Kind, Brushes.AliceBlue, Brushes.DarkSlateBlue);
        if (sql.Match != StatementMatch.Captured)
        {
            var (fill, ink) = sql.Match switch
            {
                StatementMatch.Exact => (LockColors.Held, LockColors.HeldText),
                StatementMatch.Partial => (LockColors.Requested, LockColors.RequestedText),
                _ => (Brushes.MistyRose, Brushes.Firebrick)
            };
            Badge(MatchLabel(sql.Match), fill, ink);
        }
        bar.Children.Add(new TextBlock { Text = source.Detail, VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis, Foreground = Brushes.DarkSlateGray });
        bar.ToolTip = source.Detail + Environment.NewLine + sql.Status;
    }
}
