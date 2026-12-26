using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using DeadlockAnalyser.Core.Caching;
using DeadlockAnalyser.Core.Cycles;
using DeadlockAnalyser.Core.Resources.Keys;
using DeadlockAnalyser.DeadlockWalkthrough;
using DeadlockAnalyser.Inspection;
using DeadlockAnalyser.Overview;
using DeadlockAnalyser.Shared.Dialogs;
using DeadlockAnalyser.Shared.SqlRendering;
using DeadlockAnalyser.Shell;
using DeadlockAnalyser.ViewModels.DeadlockWalkthrough;
using DeadlockAnalyser.ViewModels.Inspection;

namespace DeadlockAnalyser.IntegrationTests.Wpf;

[Apartment(ApartmentState.STA), NonParallelizable, Category("Wpf")]
public class WindowTests : IntegrationFixture
{
    [Test]
    public void ImportSelectsSingleCycleAndShowsBothWorkers()
    {
        var window = Get<MainWindow>();
        WithWindow(window, () =>
        {
            var task = window.ImportFiles([Example]);
            Until(() => task.IsCompleted);
            task.GetAwaiter().GetResult();
            var overview = Children<LockOverview>(window).Single();
            Assert.That(((ComboBox)overview.FindName("PathPicker")).SelectedIndex, Is.EqualTo(1));
            Assert.That(((DataGrid)overview.FindName("OverviewGrid")).Items.Count, Is.EqualTo(2));
            Until(() => ((Button)overview.FindName("WalkthroughButton")).IsEnabled);
        });
    }

    [Test]
    public void InspectorRendersCapturedStatementAndReasons()
    {
        var row = LockRow.Build(new(Read(Example).Single()))[0];
        var window = new SqlInspector(Get<IDialogService>(), Get<ISqlDependencyReader>(), row, "");
        WithWindow(window, () =>
        {
            var model = (SqlInspectorViewModel)window.DataContext;
            Until(() => model.CanLoadSource);
            Assert.That(model.Reasons, Has.Length.EqualTo(2));
            Assert.That(Children<RichTextBox>(window).Any(e => e.IsVisible &&
                new System.Windows.Documents.TextRange(e.Document.ContentStart, e.Document.ContentEnd)
                    .Text.Contains("UPDATE dbo.Sales")), Is.True);
        });
    }

    [Test]
    public void WalkthroughRevealsVictimOnlyAtOutcome()
    {
        var graph = Read(Example).Single();
        var details = new GraphDetails(graph);
        var window = new WalkthroughWindow(Get<IDialogService>(), Get<ISqlDependencyReader>(), details,
            CycleList.Build(details), 0, new Dictionary<int, KeyCandidate>(), "", new ResolutionCache(), graph);
        WithWindow(window, () =>
        {
            var model = (WalkthroughViewModel)window.DataContext;
            var restart = (Button)window.FindName("RestartButton");
            var complete = (Button)window.FindName("CompleteButton");
            bool VictimShown() => Children<TextBlock>(window).Any(t => t.IsVisible && t.Text.Contains("VICTIM"));
            Until(() => model.Left != null && model.Right != null);
            Assert.That(restart.IsEnabled || VictimShown(), Is.False);
            Assert.That(Children<SqlViewer>(window).Count(v => v.IsVisible), Is.EqualTo(2));
            complete.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Until(() => model.ShowVictim && VictimShown());
            Assert.That(complete.IsEnabled, Is.False);
            restart.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Until(() => model.Position == 0 && !VictimShown());
        });
    }

    private static void WithWindow(Window window, Action check)
    {
        window.Opacity = 0;
        window.ShowActivated = false;
        window.ShowInTaskbar = false;
        var previous = SynchronizationContext.Current;
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(window.Dispatcher));
        try
        {
            window.Show();
            check();
        }
        finally
        {
            SynchronizationContext.SetSynchronizationContext(previous);
            window.Close();
        }
    }

    // Pump the STA until asynchronous rendering completes, with a bounded wait.
    private static void Until(Func<bool> ready)
    {
        var deadline = System.Diagnostics.Stopwatch.StartNew();
        do
        {
            if (deadline.Elapsed > TimeSpan.FromSeconds(15)) Assert.Fail("Timed out waiting for WPF.");
            var frame = new DispatcherFrame();
            var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(10) };
            timer.Tick += (_, _) => frame.Continue = false;
            timer.Start();
            try { Dispatcher.PushFrame(frame); }
            finally { timer.Stop(); }
        } while (!ready());
    }

    private static IEnumerable<T> Children<T>(DependencyObject parent) where T : DependencyObject
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            var child = VisualTreeHelper.GetChild(parent, i);
            if (child is T match) yield return match;
            foreach (var item in Children<T>(child)) yield return item;
        }
    }
}
