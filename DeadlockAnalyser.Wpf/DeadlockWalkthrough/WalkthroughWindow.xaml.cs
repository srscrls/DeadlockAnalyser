using DeadlockAnalyser.ViewModels.DeadlockWalkthrough;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows;
using DeadlockAnalyser.Core.Caching;
using DeadlockAnalyser.Core.Cycles;
using DeadlockAnalyser.Core.Interfaces;
using DeadlockAnalyser.Core.Models;
using DeadlockAnalyser.Core.Overview;
using DeadlockAnalyser.Core.Resources.Keys;
using DeadlockAnalyser.Shared.Dialogs;
using DeadlockAnalyser.Shared;
using DeadlockAnalyser.Sources;

namespace DeadlockAnalyser.DeadlockWalkthrough;

public partial class WalkthroughWindow : Window
{
    private readonly WalkthroughViewModel model;
    private readonly string server;
    private readonly ResolutionCache cache;
    internal bool SourceChanged => model.SourceChanged;
    private readonly IDialogService dialogs;

    internal WalkthroughWindow(IDialogService dialogs, ISqlDependencyReader dependencies, GraphDetails graph, CycleList cycles, int selected,
        IReadOnlyDictionary<int, KeyCandidate> keys, string server, ResolutionCache cache, DeadlockGraph? capture)
    {
        this.dialogs = dialogs;
        model = new(dependencies, graph, cycles, keys, server, cache);
        InitializeComponent();
        DataContext = model;
        this.server = server;
        this.cache = cache;
        Width = Math.Min(Width, SystemParameters.WorkArea.Width);
        Height = Math.Min(Height, SystemParameters.WorkArea.Height);
        void FocusResource(LockEntry? entry)
        {
            First.Highlights.Focus(entry);
            Second.Highlights.Focus(entry);
        }
        First.LoadSql.Click += (_, _) => LoadSource(model.Left);
        Second.LoadSql.Click += (_, _) => LoadSource(model.Right);
        First.ResourceHovered += FocusResource;
        Second.ResourceHovered += FocusResource;
        First.InspectSql += InspectSql;
        Second.InspectSql += InspectSql;
        First.Cards.Margin = new Thickness(0, 0, 64, 0);
        Second.Cards.Margin = new Thickness(64, 0, 0, 0);
        if (capture != null)
        {
            void InspectResource(LockEntry entry)
            {
                dialogs.InspectResource(this, server, capture, entry.Resource, entry.Candidate, cache.Mapping);
            }
            First.InspectResource += InspectResource;
            Second.InspectResource += InspectResource;
        }
        model.PropertyChanged += (_, _) => Display();
        Cycles.ItemsSource = model.Cycles;
        Loaded += (_, _) => Cycles.SelectedIndex = selected;
        Closed += (_, _) => model.Dispose();
    }

    private async void InspectSql(WalkthroughPaneViewModel pane, int frame)
    {
        if (dialogs.InspectSql(this, pane.Row, server, frame, cache))
            await model.RefreshSourceAsync(pane);
    }

    private async void ChangeCycle(object sender, SelectionChangedEventArgs e) =>
        await model.SelectCycleAsync(Cycles.SelectedIndex);

    private async void LoadSource(WalkthroughPaneViewModel? pane)
    {
        if (pane != null && FrameSourceControls.Choose(dialogs, this, cache, pane.Row, server,
                pane.SelectedIndex, pane.Inspection.Stack.DependencyOptions))
            await model.RefreshSourceAsync(pane);
    }

    private async void Restart(object sender, RoutedEventArgs e) => await model.RestartAsync();
    private async void Back(object sender, RoutedEventArgs e) => await model.PreviousAsync();
    private async void Forward(object sender, RoutedEventArgs e) => await model.NextAsync();
    private async void Complete(object sender, RoutedEventArgs e) => await model.CompleteAsync();

    private void Display()
    {
        Heading.Foreground = model.ShowVictim ? Brushes.Firebrick : Foreground;
        if (Progress.Children.Count != model.Progress.Length)
        {
            Progress.Children.Clear();
            foreach (var step in model.Progress)
            {
                int index = step.Index;
                var button = new Button
                {
                    Padding = new Thickness(6), FontSize = 13, BorderThickness = new Thickness(0, 4, 0, 0)
                };
                button.Click += async (_, _) => await model.MoveAsync(index);
                Progress.Children.Add(button);
            }
        }
        foreach (var step in model.Progress)
        {
            var button = (Button)Progress.Children[step.Index];
            button.Content = step.Label;
            button.FontWeight = step.Current ? FontWeights.Bold : FontWeights.Normal;
            button.BorderBrush = step.Future ? Brushes.LightGray : step.Outcome ? Heading.Foreground :
                step.Pending ? Brushes.DarkOrange : LockColors.HeldText;
            if (step.Current) button.BringIntoView();
        }

        ToRight.Visibility = model.ToRight ? Visibility.Visible : Visibility.Hidden;
        ToLeft.Visibility = model.ToLeft ? Visibility.Visible : Visibility.Hidden;
        if (model.Left == null || model.Right == null)
        {
            First.Visibility = Second.Visibility = Visibility.Hidden;
            return;
        }
        First.Display(model.Left);
        Second.Display(model.Right);
        First.Visibility = Second.Visibility = Visibility.Visible;
    }
}
