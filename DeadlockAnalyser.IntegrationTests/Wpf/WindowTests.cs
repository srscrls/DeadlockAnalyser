using DeadlockAnalyser.Core.Comparison;
using DeadlockAnalyser.DatabaseMappingUI;
using DeadlockAnalyser.ExtendedEvents;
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

    private sealed class DeferredFiles : IDeadlockFileReader
    {
        public Queue<TaskCompletionSource<DeadlockImportResult>> Reads { get; } = new();
        public CancellationToken LastToken { get; private set; }

        public Task<DeadlockImportResult> ReadAsync(string[] paths, CancellationToken token)
        {
            LastToken = token;
            var read = new TaskCompletionSource<DeadlockImportResult>(TaskCreationOptions.RunContinuationsAsynchronously);
            Reads.Enqueue(read);
            return read.Task; // Simulate a blocking reader that cannot stop mid-file.
        }
    }

    [Test]
    public void CancelledFileImportPreservesSelectionAndLateCompletionCannotReplaceRetry()
    {
        var reader = new DeferredFiles();
        var model = new ViewModels.Shell.ShellViewModel(reader, Get<IDeadlockXmlReader>());
        var window = new MainWindow(model, Get<IFilePicker>(), Get<IDialogService>(), Get<LockOverview>());
        var graph = Read(Example).Single();
        DeadlockImportResult Batch(string source) => new(ComparisonBatch.Build([(source, graph)]), []);
        WithWindow(window, () =>
        {
            var first = window.ImportFiles(["first"]);
            reader.Reads.Dequeue().SetResult(Batch("first"));
            Until(() => first.IsCompleted);
            first.GetAwaiter().GetResult();
            var selected = window.Summary.SelectedItem;
            Assert.That(selected, Is.Not.Null);
            var cancelled = window.ImportFiles(["cancelled"]);
            var late = reader.Reads.Dequeue();
            Assert.That(window.CancelImportButton.IsVisible, Is.True);
            window.CancelImportButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.That(reader.LastToken.IsCancellationRequested, Is.True);
            Assert.That(window.Summary.SelectedItem, Is.SameAs(selected));
            Assert.That(window.OpenButton.IsEnabled && window.SqlButton.IsEnabled, Is.True);
            var retry = window.ImportFiles(["retry"]);
            reader.Reads.Dequeue().SetResult(Batch("retry"));
            Until(() => retry.IsCompleted);
            retry.GetAwaiter().GetResult();
            late.SetResult(Batch("cancelled"));
            Until(() => cancelled.IsCompleted);
            cancelled.GetAwaiter().GetResult();
            Assert.That(model.Selected?.Source, Is.EqualTo("retry"));
            Assert.That(window.Summary.SelectedItem, Is.SameAs(model.Selected));
            Assert.That(window.CancelImportButton.IsVisible, Is.False);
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

    [Test, Category("Simulations")]
    public void SplitWalkthroughLinksOpenTheCorrespondingTriggerAndProcedure()
    {
        var details = new GraphDetails(Read(Simulation("SplitTriggerDeadlock.xml")).Single());
        var cache = new ResolutionCache();
        // Read the two module definitions as text only. Never execute the lab setup.
        var definitions = File.ReadAllText(Simulation("SplitTriggerDeadlock.sql")).ReplaceLineEndings("\n")
            .Split("\nGO\n").Where(batch => batch.StartsWith("CREATE TRIGGER") || batch.StartsWith("CREATE PROCEDURE"))
            .Select(DeadlockAnalyser.Core.Sources.SqlSource.Paste).ToArray();
        Assert.That(definitions.Length, Is.EqualTo(2));
        foreach (var worker in details.Processes)
            for (int i = 0; i < definitions.Length; i++)
                cache.SelectSource(worker.Process, i, definitions[i]);
        CheckWalkthroughLinks(details, cache, true);
    }

    [Test, Category("Simulations")]
    public void SimulatedWalkthroughLinks()
    {
        var files = Directory.GetFiles(Path.GetDirectoryName(Simulation("PageConversionDev.xml"))!, "*.xml");
        Assert.That(files.Length, Is.GreaterThanOrEqualTo(13));
        foreach (var file in files)
        {
            TestContext.Progress.WriteLine(Path.GetFileName(file));
            CheckWalkthroughLinks(new GraphDetails(Read(file).Single()), new ResolutionCache());
        }
    }

    private void CheckWalkthroughLinks(GraphDetails graph, ResolutionCache cache, bool split = false)
    {
        var window = new WalkthroughWindow(Get<IDialogService>(), Get<ISqlDependencyReader>(), graph,
            CycleList.Build(graph), 0, new Dictionary<int, KeyCandidate>(), "", cache, null);
        WithWindow(window, () =>
        {
            var model = (WalkthroughViewModel)window.DataContext;
            Until(() => model.Left != null);
            window.CompleteButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Until(() => model.ShowVictim && model.Left != null);
            int step = model.Position;
            foreach (var pane in new[] { window.First, window.Second })
            {
                var worker = (WalkthroughPaneViewModel)pane.WorkerPanel.DataContext;
                foreach (var card in new[] { pane.Owned, pane.Waiting })
                {
                    var vm = (WalkthroughCardViewModel)card.DataContext;
                    var icon = (FrameworkElement)card.Info.Content;
                    var face = (Border)card.Info.Template.FindName("Face", card.Info);
                    bool pending = vm.Entry!.Pending;
                    Assert.That(card.Info.Foreground.ToString(), Is.EqualTo(pending ? "#FF884407" : "#FF11574B"));
                    Assert.That(face.Background.ToString(), Is.EqualTo(card.Info.IsMouseOver ? "#FFE9ECEF" : "#FFFFFFFF"));
                    if (!card.Info.IsMouseOver && !card.Info.IsKeyboardFocused)
                        Assert.That(face.BorderBrush.ToString(), Is.EqualTo(pending ? "#FFB57C42" : "#FF528E80"));
                    var origin = icon.TranslatePoint(new Point(), card.Info);
                    Assert.That(origin.X, Is.InRange(0d, card.Info.ActualWidth - icon.ActualWidth));
                    Assert.That(origin.Y, Is.InRange(0d, card.Info.ActualHeight - icon.ActualHeight));
                    card.Info.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    Until(() => card.Explanation.IsOpen && card.Body.Content is LockDetailsView);
                    Assert.That(((LockDetailsView)card.Body.Content).DataContext, Is.SameAs(vm.Explanation));
                    Assert.That(vm.Explanation!.Reason, Is.Not.Empty);
                    if (split)
                    {
                        Assert.That(vm.FrameIndex, Is.EqualTo(card == pane.Owned ? 1 : 0));
                        Assert.That(vm.Explanation.Reason, Does.Contain(card == pane.Owned ? "likely acquired X" : "requests S"));
                    }
                    if (card == pane.Owned || split)
                        CheckInspector(window, card.Inspect, worker.Row, vm.FrameIndex ?? worker.SelectedIndex);
                    else card.DismissButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    Assert.That(card.Explanation.IsOpen, Is.False);
                }
                if (split)
                {
                    var links = Children<WalkthroughStatementView>(pane).Select(v => v.Procedure).ToArray();
                    Assert.That(links.Length, Is.EqualTo(2));
                    CheckInspector(window, links[0], worker.Row, 1);
                    CheckInspector(window, links[1], worker.Row, 0);
                }
                else if (pane.Procedure.IsVisible)
                    CheckInspector(window, pane.Procedure, worker.Row, worker.SelectedIndex);
            }
            Assert.That(model.Position, Is.EqualTo(step));
        });
    }

    private static void CheckInspector(Window owner, Button link, LockRow row, int index)
    {
        Assert.That(link.IsVisible, Is.True);
        SqlInspectorViewModel? selected = null;
        owner.Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () =>
        {
            if (owner.OwnedWindows.OfType<SqlInspector>().FirstOrDefault() is not { } inspector) return;
            selected = inspector.DataContext as SqlInspectorViewModel;
            inspector.Close();
        });
        link.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Assert.That(selected?.Row, Is.SameAs(row));
        Assert.That(selected!.SelectedIndex, Is.EqualTo(index));
        Assert.That(selected.Selected.IsExpanded, Is.True);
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

    private sealed class RetryReader(DeadlockGraph graph) : IExtendedEventsReader
    {
        public int Calls { get; private set; }
        public bool Ring { get; private set; }

        public Task<DeadlockImportResult> ReadAsync(string server, bool ring, int days, int limit, CancellationToken token)
        {
            Ring = ring;
            if (++Calls == 1) throw new TimeoutException("Test timeout");
            var batch = Calls == 2 ? ComparisonBatch.Build([]) : ComparisonBatch.Build([("sample", graph)]);
            return Task.FromResult(new DeadlockImportResult(batch, []));
        }
    }

    [Test]
    public void EventDialogAllowsRetryAfterTimeoutAndEmptyResult()
    {
        var reader = new RetryReader(Read(Example).Single());
        var window = new EventWindow(reader);
        WithWindow(window, () =>
        {
            Assert.That(window.SourceChoice.SelectedIndex, Is.Zero);
            Assert.That(window.AutoResolveResources, Is.True);
            foreach (var message in new[] { "Test timeout", "No usable" })
            {
                window.ReadEvents.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Until(() => window.ReadEvents.IsEnabled && window.Notice.Text.Contains(message));
                Assert.That(window.AutoResolve.IsEnabled, Is.True);
            }
            window.AutoResolve.IsChecked = false;
            window.SourceChoice.SelectedIndex = 1;
            window.Local.IsChecked = false;
            window.Server.Text = "  test-server  ";
            var model = (ViewModels.ExtendedEvents.ExtendedEventsViewModel)window.DataContext;
            var retry = model.ImportAsync();
            Until(() => retry.IsCompleted);
            Assert.That(retry.GetAwaiter().GetResult(), Is.True);
            Assert.That(reader.Ring, Is.True);
            Assert.That(window.SelectedServer, Is.EqualTo("test-server"));
            Assert.That(window.AutoResolveResources, Is.False);
        });
    }

    [Test, Category("LocalDB")]
    public void RestoreDialogListsAndValidatesLocalCopy()
    {
        var graph = Read(Simulation("RestoredBookmarkLookup.xml")).Single();
        var server = Setting("RestoredServer");
        var target = Setting("RestoredDatabase");
        var window = new RestoreWindow(Get<IDatabaseCatalog>(), Get<IDatabaseMappingValidator>(), graph, "localhost", null);
        WithModal(window, () =>
        {
            window.Destination.Text = "Previous";
            window.Server.Text = server;
            Until(() => window.Destination.Text == "");
            window.ListButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Until(() => window.ListButton.IsEnabled);
            Assert.That(window.Destination.Items.Contains(target), Is.True, window.Status.Text);
            window.Destination.SelectedItem = target;
            window.ApplyButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        });
        Assert.That(window.Mapping?.Target, Is.EqualTo(target));
        Assert.That(window.Mapping?.Server, Is.EqualTo(server));
    }

    [Test, Category("ExtendedEvents")]
    public void ImportDialogReturnsLiveReportsAndSelectedOptions()
    {
        var server = Setting("Server");
        var window = new EventWindow(Get<IExtendedEventsReader>());
        WithModal(window, () =>
        {
            window.Local.IsChecked = false;
            window.Server.Text = server;
            window.Days.Text = "365";
            window.AutoResolve.IsChecked = false;
            window.ReadEvents.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        });
        Assert.That(window.Result?.Batch.Imported, Is.Positive);
        Assert.That(window.SelectedServer, Is.EqualTo(server));
        Assert.That(window.AutoResolveResources, Is.False);
    }

    private static void WithModal(Window window, Action submit)
    {
        window.Opacity = 0;
        window.ShowActivated = false;
        window.ShowInTaskbar = false;
        var timeout = new DispatcherTimer { Interval = TimeSpan.FromSeconds(60) };
        timeout.Tick += (_, _) => window.Close();
        var submission = window.Dispatcher.InvokeAsync(submit, DispatcherPriority.ApplicationIdle);
        // ShowDialog runs a nested dispatcher. Propagate any setup/assertion failures to NUnit.
        submission.Task.ContinueWith(_ => window.Dispatcher.InvokeAsync(window.Close),
            TaskContinuationOptions.OnlyOnFaulted);
        timeout.Start();
        try
        {
            var accepted = window.ShowDialog();
            submission.Task.GetAwaiter().GetResult();
            Assert.That(accepted, Is.True, "Dialog did not accept the selection.");
        }
        finally { timeout.Stop(); }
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
