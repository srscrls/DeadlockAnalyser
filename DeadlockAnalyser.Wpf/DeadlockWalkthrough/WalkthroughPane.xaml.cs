using DeadlockAnalyser.ViewModels.DeadlockWalkthrough;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using DeadlockAnalyser.Core.Overview;
using DeadlockAnalyser.Shared;
using DeadlockAnalyser.Shared.SqlRendering;
using DeadlockAnalyser.Sources;
using DeadlockAnalyser.Core.Sources;
using DeadlockAnalyser.Core.Sql;

namespace DeadlockAnalyser.DeadlockWalkthrough;

public partial class WalkthroughPane : UserControl
{
    private WalkthroughPaneViewModel? model;
    internal event Action<LockEntry>? InspectResource;
    internal event Action<WalkthroughPaneViewModel, int>? InspectSql;
    internal event Action<LockEntry?>? ResourceHovered;
    internal SqlHighlights Highlights { get; } = new();

    private static readonly Brush VictimInk = new SolidColorBrush(Color.FromRgb(174, 32, 61));
    private static readonly Brush VictimFill = new SolidColorBrush(Color.FromRgb(255, 240, 243));
    private static readonly Brush PanelBorder = new SolidColorBrush(Color.FromRgb(209, 223, 232));

    public WalkthroughPane()
    {
        InitializeComponent();
        DataContext = null;
        foreach (var card in new[] { Owned, Waiting })
        {
            card.MouseEnter += (_, _) => ResourceHovered?.Invoke(card.Entry);
            card.MouseLeave += (_, _) => ResourceHovered?.Invoke(null);
            card.InspectResource += entry => InspectResource?.Invoke(entry);
            card.InspectSql += index =>
            {
                if (model != null) InspectSql?.Invoke(model, index ?? model.SelectedIndex);
            };
        }
    }

    internal void Display(WalkthroughPaneViewModel pane)
    {
        model = null;
        WorkerPanel.DataContext = pane;
        var victim = pane.IsVictim;
        WorkerPanel.Background = victim ? VictimFill : Brushes.White;
        WorkerPanel.BorderBrush = victim ? VictimInk : PanelBorder;
        WorkerPanel.BorderThickness = victim ? new Thickness(4, 2, 2, 2) : new Thickness(1);
        Session.Foreground = victim ? VictimInk : Foreground;
        Session.FontWeight = State.FontWeight = victim ? FontWeights.Bold : FontWeights.SemiBold;
        Session.FontSize = victim ? 20 : 17;
        State.FontSize = victim ? 15 : 13;
        State.Foreground = victim ? Brushes.White : pane.Wait != null ? LockColors.RequestedText : LockColors.HeldText;
        Badge.Background = victim ? VictimInk : pane.Wait != null ? LockColors.Requested : LockColors.Held;
        Frames.ItemsSource = pane.Frames;
        Frames.SelectedIndex = pane.SelectedIndex;
        Owned.Display(pane.HeldCard);
        Waiting.Display(pane.RequestedCard);
        model = pane;
        Render(pane);
    }

    private void ChangeFrame(object sender, SelectionChangedEventArgs e)
    {
        if (model == null || Frames.SelectedIndex < 0) return;
        model.SelectFrame(Frames.SelectedIndex);
        Render(model);
    }

    private void ToggleBoth(object sender, RoutedEventArgs e)
    {
        if (model == null) return;
        model.ShowBoth = Both.IsChecked == true;
        Render(model);
    }

    private void InspectSelected(object sender, RoutedEventArgs e)
    {
        if (model != null) InspectSql?.Invoke(model, model.SelectedIndex);
    }

    private void Render(WalkthroughPaneViewModel pane)
    {
        var index = pane.SelectedIndex;
        var sql = pane.Inspection.Stack.Sources[index];
        FrameSourceControls.Show(SourceBar, pane.Inspection.Sources[index], sql);
        Frames.ToolTip = sql.Status;
        Both.Content = pane.ToggleLabel;
        Both.Visibility = pane.CanToggle ? Visibility.Visible : Visibility.Collapsed;
        Both.IsChecked = pane.ShowBoth;
        SourceBar.Visibility = pane.ShowBoth && pane.CanToggle ? Visibility.Collapsed : Visibility.Visible;
        Highlights.Clear();
        Source.Children.Clear();
        var statements = pane.Statements();
        var frames = pane.Row.Worker.Process.Frames;
        bool Named(int i) => i < frames.Length && ProcedureAddress.Named(frames[i]);
        Procedure.Visibility = statements.Length == 1 && Named(index) ? Visibility.Visible : Visibility.Collapsed;
        ProcedureName.Text = Named(index) ? SqlObjectName.ShortLabel(frames[index].Procedure!) : "";
        WalkthroughStatementView CreateStatement(WalkthroughStatementViewModel statement, int? frame) =>
            new(statement, Highlights, frame is int i && Named(i) ? () => InspectSql?.Invoke(pane, i) : null);
        var first = CreateStatement(statements[0], pane.HeldCard.FrameIndex);
        if (statements.Length == 2)
        {
            var pair = new System.Windows.Controls.Primitives.UniformGrid { Rows = 2, Columns = 1 };
            pair.Children.Add(first);
            pair.Children.Add(CreateStatement(statements[1], pane.RequestedCard.FrameIndex));
            Source.Children.Add(pair);
        }
        else if (pane.ShowBoth && pane.Dependencies.Length > 0)
            ShowDependencies(pane, first);
        else Source.Children.Add(first);
    }

    private void ShowDependencies(WalkthroughPaneViewModel pane, WalkthroughStatementView first)
    {
        var chain = pane.Dependencies;
        var grid = new Grid();
        grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(3, GridUnitType.Star) });
        grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(2, GridUnitType.Star) });
        grid.Children.Add(first);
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
        var editors = new Dictionary<int, WalkthroughStatementView>();
        void ShowLevel()
        {
            int selected = levels.SelectedIndex;
            if (selected < 0) return;
            if (!editors.TryGetValue(selected, out var editor))
                editors[selected] = editor = new WalkthroughStatementView(pane.DependencyAt(selected), Highlights);
            content.Content = editor;
        }
        levels.SelectionChanged += (_, _) => ShowLevel();
        ShowLevel();
        Grid.SetRow(path, 1);
        grid.Children.Add(path);
        Source.Children.Add(grid);
    }
}
