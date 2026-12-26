using DeadlockAnalyser.ViewModels.Sources;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows;
using DeadlockAnalyser.Core.Inspection;
using DeadlockAnalyser.Core.Models;
using DeadlockAnalyser.Core.Overview;
using DeadlockAnalyser.Core.Sources;
using DeadlockAnalyser.Shared.SqlRendering;
using DeadlockAnalyser.Shared;
using DeadlockAnalyser.Sources;

namespace DeadlockAnalyser.DeadlockWalkthrough;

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
    internal IReadOnlyDictionary<SqlDependency, (int Depth, SqlSource? Source)> Options => stack.DependencyOptions;
    private StackInspection stack = null!;
    private LockEntry? owner;
    private LockEntry? wait;
    private bool updating;
    private ProcessDetails worker = null!;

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
        worker = row.Worker;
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
        Both.IsChecked = true;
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
        if (entry.KeyValue != null)
        {
            title = $"{role}   ·   {entry.Reference}   ·   {entry.KeyValue}   ·   {entry.Resource.Resource.IndexName}";
            detail = entry.Candidate?.Note is { } note
                ? $"{entry.Resource.Table ?? entry.DisplayName}   ·   {note}"
                : $"{entry.DisplayName}   ·   {entry.Resource.Resource.Id}";
        }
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
                entry.Mode, Title = title, Detail = detail, Tooltip = title + "\n" + detail + "\n" + entry.Location,
                Entry = entry, Link = clickable ? Visibility.Visible : Visibility.Collapsed,
                Plain = clickable ? Visibility.Collapsed : Visibility.Visible
            }
        };
    }

    private void ChangeFrame(object sender, SelectionChangedEventArgs e)
    {
        if (updating || Frames.SelectedIndex < 0) return;
        Both.IsChecked = false;
        Render();
    }

    private void ToggleBoth(object sender, RoutedEventArgs e) => Render();

    // Preserve procedure line numbers and only highlight references inside the excerpt.
    private static SqlInspection StatementOnly(SqlInspection sql, int start, int end)
    {
        return sql with
        {
            Text = sql.Text[start..end],
            FirstLine = sql.FirstLine + sql.Text.AsSpan(0, start).Count('\n'),
            Start = sql.Start < 0 ? -1 : 0,
            End = sql.End < 0 ? -1 : end - start,
            Hits = sql.Hits.Where(h => h.Offset >= start && h.Offset + h.Length <= end)
                .Select(h => h with { Offset = h.Offset - start }).ToArray(),
            Acquisitions = sql.Acquisitions.Select(a => a with { Start = a.Start - start, End = a.End - start }).ToArray(),
            Scopes = []
        };
    }

    private void Render()
    {
        int index = Frames.SelectedIndex;
        SourceBar.Visibility = Visibility.Visible;
        FrameSourceControls.Show(SourceBar, Sources[index], stack.Sources[index]);
        Frames.ToolTip = stack.Sources[index].Status;
        Highlights.Clear();
        Source.Children.Clear();
        Both.Content = "Both statements";
        if (wait != null && index == 0 && stack.Dependencies.TryGetValue(wait, out var chain))
        {
            Both.Content = "Show dependency";
            Both.Visibility = Visibility.Visible;
            if (Both.IsChecked == true)
            {
                SourceBar.Visibility = Visibility.Collapsed;
                var grid = new Grid();
                grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(3, GridUnitType.Star) });
                grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(2, GridUnitType.Star) });
                grid.Children.Add(Editor(index, false));
                var path = new DockPanel();
                var content = new ContentControl { HorizontalContentAlignment = HorizontalAlignment.Stretch,
                    VerticalContentAlignment = VerticalAlignment.Stretch };
                var levels = new ComboBox
                {
                    ItemsSource = chain.Select((s,i) => $"{i+1} / {chain.Length}   {s.Status}").ToArray(),
                    SelectedIndex = chain.Length - 1, Background = LockColors.Requested,
                    Foreground = LockColors.RequestedText, FontWeight = FontWeights.SemiBold,
                    ToolTip = "Likely path · " + string.Join(" → ", chain.Select(s => s.Status)),
                    Visibility = chain.Length > 1 ? Visibility.Visible : Visibility.Collapsed
                };
                DockPanel.SetDock(levels, Dock.Top);
                path.Children.Add(levels);
                path.Children.Add(content);
                var entry = wait;
                var editors = new Dictionary<int, DockPanel>();
                void ShowLevel()
                {
                    int selected = levels.SelectedIndex;
                    if (selected < 0) return;
                    if (!editors.TryGetValue(selected, out var editor))
                        editors[selected] = editor = chain.Length == 1 ? StatementPanel(index, entry, chain[selected]) :
                            DependencyEditor(chain[selected], entry);
                    content.Content = editor;
                }
                levels.SelectionChanged += (_, _) => ShowLevel();
                ShowLevel();
                Grid.SetRow(path, 1);
                grid.Children.Add(path);
                Source.Children.Add(grid);
                return;
            }
        }
        else if (owner != null && wait != null && stack.Matches.TryGetValue(owner, out var held) &&
            stack.Matches.TryGetValue(wait, out var requested) && held.FrameIndex != requested.FrameIndex)
        {
            Both.Visibility = Visibility.Visible;
            if (Both.IsChecked == true)
            {
                SourceBar.Visibility = Visibility.Collapsed;
                var pair = new System.Windows.Controls.Primitives.UniformGrid { Rows = 2, Columns = 1 };
                pair.Children.Add(StatementPanel(held.FrameIndex, owner));
                pair.Children.Add(StatementPanel(requested.FrameIndex, wait));
                Source.Children.Add(pair);
                return;
            }
        }
        else Both.Visibility = Visibility.Collapsed;
        Source.Children.Add(Editor(index, false));
    }

    private DockPanel StatementPanel(int index, LockEntry entry, SqlInspection? dependency = null)
    {
        var panel = new DockPanel();
        var source = stack.Sources[index];
        var ink = entry.Pending ? LockColors.RequestedText : LockColors.HeldText;
        var fill = entry.Pending ? LockColors.Requested : LockColors.Held;
        string fullName = dependency?.Status ?? FrameSources.Name(worker, index);
        string name = dependency != null ? "Likely via " + dependency.Status.Split(" · ").Last() : string.Join(".", fullName.Split('.').TakeLast(2));
        var heading = new DockPanel
        {
            Background = fill, Margin = new Thickness(0, 1, 0, 3),
            ToolTip = $"{fullName}\n{Sources[index].Kind} · {Sources[index].Detail}\n{source.Status}"
        };
        heading.Children.Add(new Border
        {
            Background = ink, Padding = new Thickness(9, 5, 9, 5), Margin = new Thickness(0, 0, 9, 0),
            CornerRadius = new CornerRadius(4),
            Child = new TextBlock
            {
                Text = dependency?.ObjectKind.ToUpperInvariant() ?? $"FRAME {index+1}   {source.ObjectKind.ToUpperInvariant()}",
                Foreground = Brushes.White, FontWeight = FontWeights.Bold, FontSize = 13
            }
        });
        var role = new TextBlock
        {
            Text = dependency != null ? entry.Reference + " · " + entry.Mode : entry.Pending ? "Waiting" : "Likely acquisition",
            Foreground = ink, Margin = new Thickness(8,0,8,0), FontSize = 13,
            VerticalAlignment = VerticalAlignment.Center
        };
        DockPanel.SetDock(role, Dock.Right);
        heading.Children.Add(role);
        heading.Children.Add(new TextBlock
        {
            Text = name, FontWeight = FontWeights.Bold, Foreground = ink, FontSize = 16,
            TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center
        });
        DockPanel.SetDock(heading, Dock.Top);
        panel.Children.Add(heading);
        panel.Children.Add(dependency == null ? Editor(index, true) :
            DependencyEditor(dependency, entry));
        return panel;
    }

    private DockPanel DependencyEditor(SqlInspection dependency, LockEntry entry) =>
        RenderEditor(StatementOnly(dependency, dependency.Start, dependency.End), [entry],
            dependency.Hits[0].Offset - dependency.Start, true);

    private DockPanel Editor(int index, bool excerpt)
    {
        var source = stack.Sources[index];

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
        if (excerpt && focus >= 0)
        {
            sql = StatementOnly(sql, focus, requested ? sql.End : acquisitions[0].End);
            focus = 0;
        }
        return RenderEditor(sql, requests, focus, excerpt);
    }

    private DockPanel RenderEditor(SqlInspection sql, LockEntry[] requests, int focus, bool excerpt)
    {
        bool requested = requests.Length > 0;
        int line = focus < 0 ? -1 : sql.Text.AsSpan(0, focus).Count('\n');
        var editor = new RichTextBox
        {
            IsReadOnly = true, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            FontFamily = new FontFamily("Consolas"), FontSize = 14, BorderThickness = new Thickness(0),
            Padding = new Thickness(4)
        };
        editor.Document.LineHeight = excerpt ? 18 : 21;
        var starts = SqlSourceRenderer.Render(sql, editor, Highlights, requests, focus);
        if (!excerpt && requested && requests.Any(stack.Dependencies.ContainsKey))
        {
            // Keep the earlier acquisition in view when both statements fit.
            editor.Loaded += (_, _) =>
            {
                editor.UpdateLayout();
                int first = sql.Acquisitions.FirstOrDefault()?.Start ?? focus;
                int top = sql.Text.AsSpan(0, first).Count('\n');
                int bottom = sql.Text.AsSpan(0, sql.End).Count('\n');
                double height = editor.Document.LineHeight;
                int visible = (int)(editor.ViewportHeight / height);
                int start = bottom - top + 1 <= visible ? top : line;
                editor.ScrollToVerticalOffset(Math.Max(0, start - 1) * height);
            };
        }
        if (excerpt && focus == 0) editor.Loaded += (_, _) => editor.ScrollToHome();
        var panel = new DockPanel();
        panel.Children.Add(new SqlLineNumbers(editor, starts, sql, line,
            requested ? LockColors.RequestedText : LockColors.HeldText));
        panel.Children.Add(editor);
        return panel;
    }
}
