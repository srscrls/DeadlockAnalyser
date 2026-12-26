using DeadlockAnalyser.ViewModels.Sources;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows;
using DeadlockAnalyser.Core.Caching;
using DeadlockAnalyser.Core.Inspection;
using DeadlockAnalyser.Core.Overview;
using DeadlockAnalyser.Core.Sources;
using DeadlockAnalyser.Shared.Dialogs;
using DeadlockAnalyser.Shared;

namespace DeadlockAnalyser.Sources;

internal static class FrameSourceControls
{
    internal static bool Choose(IDialogService dialogs, Window owner, ResolutionCache cache, LockRow row, string server, int index,
        IReadOnlyDictionary<SqlDependency, (int Depth, SqlSource? Source)>? options = null)
    {
        var result = dialogs.ChooseSource(owner, row, server, index, FrameSources.Resolve(cache, row.Worker, server)[index],
            index == 0 ? options : null, cache.Mapping);
        if (result is not { } dialog) return false;
        if (dialog.Target is { } target)
        {
            var overrides = cache.Dependencies(row.Worker.Process);
            if (dialog.Selection.Type == SqlSourceType.Captured) overrides.Remove(target.Key);
            else overrides[target.Key] = dialog.Selection;
        }
        else cache.SelectSource(row.Worker.Process, index, dialog.Selection);
        return true;
    }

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
            Badge(FrameSources.MatchLabel(sql.Match), fill, ink);
        }
        bar.Children.Add(new TextBlock { Text = source.Detail, VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis, Foreground = Brushes.DarkSlateGray });
        bar.ToolTip = source.Detail + Environment.NewLine + sql.Status;
    }
}
