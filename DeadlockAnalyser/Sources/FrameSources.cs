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
using DeadlockAnalyser.Shared;
using Frame = DeadlockAnalyser.Core.Models.Frame;

namespace DeadlockAnalyser.Sources;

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
            if (ProcedureAddress.Named(frame))
            {
                var (db, schema, name) = ProcedureAddress.Address(worker, frame);
                if (cache.Definition(server, db, schema, name) is { } definition)
                    return new SqlSource("SQL Server", definition, $"{server} / {cache.DatabaseFor(db)}.{schema}.{name}");
            }
            return SqlSource.Captured;
        }).ToArray();

    internal static Task<StackInspection> InspectAsync(ISqlDependencyReader dependencyReader, ResolutionCache cache, LockRow row,
        string server, SqlSource[] sources, CancellationToken token)
    {
        var process = row.Worker.Process;
        var frames = FrameSources.Frames(row.Worker);

        var definitions = sources.Select(s => s.Definition).ToArray();
        var locks = row.Held.Concat(row.Requested).ToArray();
        var (db, schema, name) = ProcedureAddress.Address(row.Worker, frames[0]);

        var manual = cache.Dependencies(process).ToArray();
        return Task.Run(async () =>
        {
            var stack = new StackInspection(frames, definitions, locks, process.InputBuffer);
            Dictionary<string, SqlSource> dependencies = new(StringComparer.OrdinalIgnoreCase);
            try
            {
                if (sources[0].Kind == "SQL Server" && sources[0].Detail == $"{server} / {cache.DatabaseFor(db)}.{schema}.{name}" &&
                    locks.Any(e => e.Pending && !e.Exchange && !stack.Matches.ContainsKey(e)))
                    dependencies = await dependencyReader.DependenciesAsync(server, cache.DatabaseFor(db), schema, name, token, cache.Mapping?.TargetId, db);
            }
            catch (Exception ex) when (ex is System.Data.Common.DbException or InvalidOperationException or OperationCanceledException)
            {
                stack.Sources[0] = stack.Sources[0] with { Status = stack.Sources[0].Status + " Dependency metadata unavailable." };
            }
            foreach (var (key, source) in manual) dependencies[key] = source;
            SqlDependency.Apply(stack, locks, db, dependencies);
            return stack;
        });
    }

    internal static bool Choose(IDialogService dialogs, Window owner, ResolutionCache cache, LockRow row, string server, int index,
        IReadOnlyDictionary<SqlDependency, (int Depth, SqlSource? Source)>? options = null)
    {
        var result = dialogs.ChooseSource(owner, row, server, index, Resolve(cache, row.Worker, server)[index],
            index == 0 ? options : null, cache.Mapping);
        if (result is not { } dialog) return false;
        if (dialog.Target is { } target)
        {
            var overrides = cache.Dependencies(row.Worker.Process);
            if (dialog.Selection.Definition == null) overrides.Remove(target.Key);
            else overrides[target.Key] = dialog.Selection;
        }
        else cache.SelectSource(row.Worker.Process, index, dialog.Selection);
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
