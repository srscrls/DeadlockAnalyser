using DeadlockAnalyser.Core.Analysis;
using DeadlockAnalyser.Core.Resources.Keys;
using DeadlockAnalyser.Core.Caching;
using DeadlockAnalyser.Core.Cycles;
using DeadlockAnalyser.Core.DeadlockWalkthrough;
using DeadlockAnalyser.ViewModels.DeadlockWalkthrough;
using DeadlockAnalyser.ViewModels.Inspection;

namespace DeadlockAnalyser.IntegrationTests.Xml;

[Category("Xml")]
public class CaptureTests : IntegrationFixture
{
    [Test]
    public async Task DuplicateFilesProduceOneGraphAndOneWalkthrough()
    {
        var batch = await Get<IDeadlockFileReader>().ReadAsync([Example, Example], default);
        Assert.That(batch.Notes, Is.Empty);
        Assert.That(batch.Batch.Imported, Is.EqualTo(2));
        var graph = batch.Batch.Graphs.Single().Graph;
        Assert.That(CycleList.Build(new(graph)).Paths, Has.Count.EqualTo(1));
        await Check([graph]);
    }

    [Test, Category("LocalXml")]
    public async Task ExistingFiles()
    {
        var files = Directory.GetFiles(Setting("XmlDirectory"), "*.xml");
        Assert.That(files, Is.Not.Empty);
        var graphs = files.SelectMany(Read).ToArray();
        var result = await Get<IDeadlockFileReader>().ReadAsync(files, default);
        Assert.That(result.Batch.Imported, Is.EqualTo(graphs.Length));
        TestContext.Progress.WriteLine($"{files.Length} XML files, {result.Batch.Graphs.Length} distinct graphs");
        await Check(graphs);
    }

    [Test, Category("Simulations")]
    public async Task SavedSimulations()
    {
        string[] files = ["FilteredCapture.xml", "HeapCapture.xml", "LookupCapture.xml", "LookupShared.xml",
            "NonUniqueCapture.xml", "PartitionCapture.xml", "joincheck/Function.xml", "joincheck/View.xml",
            "pagecheck/ISL_PageConversion.xml", "pagecheck/PageConversion.xml", "restorecheck/RestoreCapture.xml",
            "splitcheck/SplitDeadlock.xml", "triggercheck/TriggerDeadlock.xml"];
        var graphs = files.Select(path => Read(Simulation(path)).Single()).ToArray();
        foreach (var graph in graphs) Assert.That(CycleList.Build(new(graph)).Paths, Is.Not.Empty);
        await Check(graphs);
    }

    private async Task Check(DeadlockGraph[] graphs)
    {
        int cycles = 0, frames = 0, steps = 0, reasons = 0;
        var dependencies = Get<ISqlDependencyReader>();
        foreach (var graph in graphs)
        {
            var details = new GraphDetails(graph);
            var list = CycleList.Build(details);
            var cache = new ResolutionCache();
            foreach (var row in LockRow.Build(details))
            {
                using var inspector = new SqlInspectorViewModel(dependencies, row, "", cache: cache);
                await inspector.RefreshAsync();
                Assert.That(inspector.Frames.Length, Is.EqualTo(row.Worker.Process.Frames.Length + 1));
                Assert.That(inspector.Reasons.Length, Is.EqualTo(row.Held.Length + row.Requested.Length));
                foreach (var frame in inspector.Frames)
                {
                    var sql = frame.Sql;
                    Assert.That(sql, Is.Not.Null);
                    foreach (var hit in sql!.Hits)
                        Assert.That(hit.Offset, Is.InRange(0, sql.Text.Length - hit.Length));
                    frames++;
                }
                foreach (var reason in inspector.Reasons)
                {
                    Assert.That(reason.Details.Reason, Is.Not.Empty);
                    reasons++;
                }
            }
            for (int i = 0; i < list.Paths.Count; i++)
            {
                cycles++;
                var report = PatternReport.Build(list.Paths[i], new Dictionary<int, KeyCandidate>());
                Assert.That(report.Title, Is.Not.Empty);
                if (!WalkthroughSequence.SupportsModal(details)) continue;
                using var walk = new WalkthroughViewModel(dependencies, details, list,
                    new Dictionary<int, KeyCandidate>(), "", cache);
                await walk.SelectCycleAsync(i);
                Assert.That(walk.Progress.Length, Is.EqualTo(5));
                for (int step = 0; step < walk.Progress.Length; step++)
                {
                    if (step > 0) await walk.NextAsync();
                    Assert.That(walk.Position, Is.EqualTo(step));
                    Assert.That(walk.CanRestart, Is.EqualTo(step > 0));
                    Assert.That(walk.CanShowComplete, Is.EqualTo(step < 4));
                    Assert.That(walk.ToRight, Is.EqualTo(step >= 2));
                    Assert.That(walk.ToLeft, Is.EqualTo(step >= 3));
                    foreach (var pane in new[] { walk.Left, walk.Right })
                    {
                        Assert.That(pane, Is.Not.Null);
                        Assert.That(pane!.IsVictim, Is.EqualTo(step == 4 && pane.Row.Worker.IsVictim));
                        foreach (var statement in pane.Statements())
                            Assert.That(statement.View.Focus, Is.InRange(-1, statement.View.Sql.Text.Length));
                    }
                    steps++;
                }
            }
        }
        TestContext.Progress.WriteLine($"{graphs.Length} graphs, {cycles} cycles, {frames} frames, {reasons} lock explanations, {steps} walkthrough steps");
    }
}
