using DeadlockAnalyser.Core;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace DeadlockAnalyser;

public partial class WalkthroughPane : UserControl
{
    internal event Action<LockEntry>? InspectResource;

    private void OpenResource(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: LockEntry entry }) InspectResource?.Invoke(entry);
    }

    private static readonly Brush VictimInk = new SolidColorBrush(Color.FromRgb(174, 32, 61));
    private static readonly Brush VictimFill = new SolidColorBrush(Color.FromRgb(255, 240, 243));
    private static readonly Brush PanelBorder = new SolidColorBrush(Color.FromRgb(209, 223, 232));
    internal SqlSource[] Sources { get; set; } = [];
    private StackInspection stack = null!;
    private LockEntry? owner;
    private LockEntry? wait;
    private bool updating;

    internal SqlHighlights Highlights { get; } = new();
    internal event Action<LockEntry?>? ResourceHovered;

    public WalkthroughPane()
    {
        InitializeComponent();
        Owned.MouseEnter += (_, _) => ResourceHovered?.Invoke(owner);
        Waiting.MouseEnter += (_, _) => ResourceHovered?.Invoke(wait);
        Owned.MouseLeave += (_, _) => ResourceHovered?.Invoke(null);
        Waiting.MouseLeave += (_, _) => ResourceHovered?.Invoke(null);
    }

    internal void Display(LockRow row, StackInspection inspection, LockEntry? owner,
        LockEntry? wait, bool victim, string blocker)
    {
        this.owner = owner;
        this.wait = wait;
        WorkerPanel.Background = victim ? VictimFill : Brushes.White;
        WorkerPanel.BorderBrush = victim ? VictimInk : PanelBorder;
        WorkerPanel.BorderThickness = victim ? new Thickness(4, 2, 2, 2) : new Thickness(1);
        Session.Text = row.Session;
        Session.Foreground = victim ? VictimInk : Foreground;
        Session.FontWeight = State.FontWeight = victim ? FontWeights.Bold : FontWeights.SemiBold;
        Session.FontSize = victim ? 20 : 17;
        State.FontSize = victim ? 15 : 13;
        State.Text = victim ? "VICTIM · rolled back" : wait != null ? $"Waiting for {blocker}" :
            owner == null ? "Ready" : owner.Pending ? "Queued" : owner.Exchange ? "Exchange owner" : $"Holding {owner.Mode}";
        State.Foreground = victim ? Brushes.White : wait != null ? LockColors.RequestedText : LockColors.HeldText;
        Badge.Background = victim ? VictimInk : wait != null ? LockColors.Requested : LockColors.Held;
        updating = true;
        if (stack != inspection)
        {
            stack = inspection;
            Frames.ItemsSource = stack.Sources.Select((s,i) =>
                $"Frame {i+1} · {FrameSources.Name(row.Worker, i)}").ToArray();
        }
        var target = wait ?? owner;
        Frames.SelectedIndex = target != null && stack.Matches.TryGetValue(target, out var match) ? match.FrameIndex : 0;
        updating = false;
        Render();
        Card(Owned, owner, "No lock acquired yet");
        Card(Waiting, wait, "No request yet");
    }

    private void Card(Border card, LockEntry? entry, string placeholder)
    {
        if (entry == null)
        {
            card.Background = Brushes.White;
            card.Child = new TextBlock { Text = placeholder, Foreground = Brushes.SlateGray,
                Margin = new Thickness(14), VerticalAlignment = VerticalAlignment.Center };
            return;
        }
        var ink = entry.Exchange ? Brushes.Indigo : entry.Pending ? LockColors.RequestedText : LockColors.HeldText;
        card.Background = entry.Exchange ? Brushes.Lavender : entry.Pending ? LockColors.Requested : LockColors.Held;
        var role = entry.Link.Role == "Waiter" ? "Requested" : entry.Pending ? "Queued" : entry.Exchange ? "Owner" : "Held";
        var title = $"{role}   ·   {entry.Reference}   ·   {entry.Location}";
        bool clickable = entry.HasPage || entry.KeyValue != null;
        var detail = entry.DisplayName;
        if (entry.KeyValue != null) title += "   ·   " + entry.KeyValue;
        if (stack.Matches.TryGetValue(entry, out var match))
        {
            var source = stack.Sources[match.FrameIndex];
            int line = source.Acquisitions.FirstOrDefault(a => a.Entry == entry)?.Line ??
                (source.FirstLine + source.Text.AsSpan(0, source.Start).Count('\n'));
            detail += $"   ·   {(match.Inferred ? "Likely " : "")}{match.Operation} · line {line}";
        }
        else if (!entry.Exchange) detail += "   ·   No matching SQL statement";
        card.Child = new ContentControl
        {
            ContentTemplate = (DataTemplate)Resources["Card"], Foreground = ink,
            HorizontalContentAlignment = HorizontalAlignment.Stretch, VerticalContentAlignment = VerticalAlignment.Center,
            Content = new
            {
                entry.Mode, Title = title, Detail = detail, Tooltip = title + "\n" + detail,
                Entry = entry, Link = clickable ? Visibility.Visible : Visibility.Collapsed,
                Plain = clickable ? Visibility.Collapsed : Visibility.Visible
            }
        };
    }

    private void ChangeFrame(object sender, SelectionChangedEventArgs e)
    {
        if (!updating && Frames.SelectedIndex >= 0) Render();
    }

    private void Render()
    {
        int index = Frames.SelectedIndex;
        var source = stack.Sources[index];
        FrameSources.Show(SourceBar, Sources[index], source);
        Frames.ToolTip = source.Status;
        bool Mapped(LockEntry? entry) => entry != null && stack.Matches.TryGetValue(entry, out var m) && m.FrameIndex == index;
        var acquisitions = source.Acquisitions.Where(a => a.Entry == owner).ToArray();
        var requests = new[] { owner, wait }.OfType<LockEntry>().Where(e => e.Pending && Mapped(e)).ToArray();
        bool requested = requests.Length > 0;
        var sql = source with
        {
            Acquisitions = acquisitions,
            Hits = source.Hits.Where(h => h.Entry == owner || h.Entry == wait).ToArray(),
            Start = requested ? source.Start : -1, End = requested ? source.End : -1
        };
        int focus = requested ? sql.Start : acquisitions.FirstOrDefault()?.Start ?? -1;
        int line = focus < 0 ? -1 : sql.Text.AsSpan(0, focus).Count('\n');
        var editor = new RichTextBox
        {
            IsReadOnly = true, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            FontFamily = new FontFamily("Consolas"), FontSize = 14, BorderThickness = new Thickness(0),
            Padding = new Thickness(4)
        };
        editor.Document.LineHeight = 21;
        Highlights.Clear();
        var starts = SqlSourceRenderer.Render(sql, editor, Highlights, requests, focus);
        Source.Children.Clear();
        Source.Children.Add(new SqlLineNumbers(editor, starts, sql, line,
            requested ? LockColors.RequestedText : LockColors.HeldText));
        Source.Children.Add(editor);
    }
}
