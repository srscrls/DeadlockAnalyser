using System.Windows.Documents;
using System.Windows.Media;
using DeadlockAnalyser.Core.Overview;

namespace DeadlockAnalyser.Shared.SqlRendering;

// Keep the original formatting and scroll position while a card is hovered.
internal sealed class SqlHighlights
{
    private readonly List<(Run Run, Brush Foreground, Brush? Background, LockEntry[] Entries)> runs = [];
    private static readonly Brush Dimmed = new SolidColorBrush(Color.FromRgb(94, 112, 129));

    public void Clear() => runs.Clear();

    public void Add(Run run, LockEntry[] entries)
    {
        // A single statement may own one key and request another. The wait takes
        // precedence until the user points at a specific resource.
        if (entries.Length > 0)
        {
            run.Foreground = Brushes.White;
            run.Background = entries.Any(e => e.Pending) ? LockColors.RequestedText : LockColors.HeldText;
        }
        runs.Add((run, run.Foreground, run.Background, entries));
    }

    public void Focus(LockEntry? card)
    {
        bool matched = card != null && runs.Any(r => r.Entries.Any(e => e.Number == card.Number));
        foreach (var (run, foreground, background, entries) in runs)
        {
            if (!matched)
            {
                run.Foreground = foreground;
                run.Background = background;
                continue;
            }

            var entry = entries.FirstOrDefault(e => ReferenceEquals(e, card)) ?? entries.FirstOrDefault(e => e.Number == card!.Number);
            run.Foreground = entry == null ? Dimmed : Brushes.White;
            run.Background = entry == null
                ? (entries.Length == 0 ? background : null)
                : entry.Pending ? LockColors.RequestedText : LockColors.HeldText;
        }
    }
}
