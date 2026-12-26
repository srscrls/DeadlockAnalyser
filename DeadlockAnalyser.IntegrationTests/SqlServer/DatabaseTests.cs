using DeadlockAnalyser.Core.Analysis;
using DeadlockAnalyser.Core.Caching;
using DeadlockAnalyser.Core.Cycles;
using DeadlockAnalyser.Core.Resources;
using DeadlockAnalyser.Core.Resources.Keys;
using DeadlockAnalyser.Core.Resources.Pages;
using DeadlockAnalyser.Core.Sources;
using DeadlockAnalyser.ViewModels.Inspection;
using DeadlockAnalyser.ViewModels.Overview;

namespace DeadlockAnalyser.IntegrationTests.SqlServer;

public class DatabaseTests : IntegrationFixture
{
    [Test, Category("ExtendedEvents")]
    public async Task ReadSystemHealthAndAnalyseCycles()
    {
        var result = await Get<IExtendedEventsReader>().ReadAsync(Setting("Server"), false, 365, 100, default);
        Assert.That(result.Batch.Graphs, Is.Not.Empty);
        var cycles = result.Batch.Graphs.SelectMany(g => CycleList.Build(new(g.Graph)).Paths).ToArray();
        Assert.That(cycles, Is.Not.Empty);
        foreach (var path in cycles)
            Assert.That(PatternReport.Build(path, new Dictionary<int, KeyCandidate>()).Title, Is.Not.Empty);
        TestContext.Progress.WriteLine($"{result.Batch.Graphs.Length} Extended Events captures, {cycles.Length} cycles");
    }

    [Test, Category("ExtendedEvents")]
    public async Task NestedSimulationResolvesMultipleDependencyLevels()
    {
        var marker = Setting("NestedSimulation");
        var server = Setting("Server");
        var result = await Get<IExtendedEventsReader>().ReadAsync(server, false, 365, 100, default);
        var sample = result.Batch.Graphs.FirstOrDefault(g => g.Graph.Resources.Any(r =>
            r.ObjectName?.Contains(marker, StringComparison.OrdinalIgnoreCase) == true));
        Assert.That(sample, Is.Not.Null, "Nested simulation missing from retained events. See examples/NestedDeadlock.sql.");
        var results = await Inspect(sample!.Graph, server, new());
        foreach (var resultFrame in results)
        {
            var path = resultFrame.Stack.Dependencies.Values.Single();
            Assert.That(path.Length, Is.GreaterThanOrEqualTo(2));
            Assert.That(path.All(step => step.Hits.Count > 0), Is.True);
        }
    }

    [TestCase("FilteredCapture.xml")]
    [TestCase("HeapCapture.xml")]
    [TestCase("LookupCapture.xml")]
    [TestCase("LookupShared.xml")]
    [TestCase("NonUniqueCapture.xml")]
    [TestCase("PartitionCapture.xml")]
    [Category("SqlServer")]
    public async Task ReadIndexOrHeapRecords(string file)
    {
        var graph = Read(Simulation(file)).Single();
        await CheckRecords(graph, Setting("Server"), null);
    }

    private async Task CheckRecords(DeadlockGraph graph, string server, DatabaseMapping? mapping)
    {
        var resources = graph.Resources.Where(r => r.Type is "keylock" or "ridlock").ToArray();
        Assert.That(resources.Length, Is.EqualTo(2));
        foreach (var resource in resources)
        {
            var target = ResourceLocator.From(graph, resource);
            var reader = Get<IKeyRecordReader>();
            var preview = await reader.ReadAsync(server, target.Database!, graph, target, false, default, mapping);
            var row = await reader.ReadAsync(server, target.Database!, graph, target, true, default, mapping);
            Assert.That(row.Columns, Is.Not.Empty, row.Report);
            Assert.That(preview.Key, Is.Not.Null, preview.Report);
            Assert.That(row.Key, Is.Not.Null, row.Report);
            Assert.That(row.Key!.Value, Is.EqualTo(preview.Key!.Value));
            Assert.That(row.Key.Hash, Is.EqualTo(preview.Key.Hash));
            if (mapping != null) Assert.That(row.Columns["OrderNo"], Is.EqualTo("101"));
        }
    }

    [Test, Category("SqlServer")]
    public async Task ReadPageSlots()
    {
        var graph = Read(Simulation("pagecheck/ISL_PageConversion.xml")).Single();
        var pages = graph.Resources.Where(r => r.Type == "pagelock").ToArray();
        Assert.That(pages, Is.Not.Empty);
        foreach (var page in pages)
        {
            var result = await Get<IPageReader>().ReadAsync(Setting("Server"), ResourceLocator.From(graph, page), default);
            Assert.That(PageField.Records(result.Fields).Rows.Count, Is.Positive);
        }
    }

    [TestCase("joincheck/View.xml", "View")]
    [TestCase("joincheck/Function.xml", "Inline TVF")]
    [TestCase("splitcheck/SplitDeadlock.xml", "Trigger")]
    [TestCase("triggercheck/TriggerDeadlock.xml", "Trigger")]
    [Category("SqlServer")]
    public async Task ReadModulesAndTraceWaitingStatements(string file, string kind)
    {
        var graph = Read(Simulation(file)).Single();
        var results = await Inspect(graph, Setting("Server"), new());
        foreach (var result in results)
        {
            if (kind == "Trigger")
            {
                Assert.That(result.Stack.Sources[0].IsTrigger, Is.True);
                if (file.StartsWith("splitcheck", StringComparison.Ordinal))
                    Assert.That(result.Stack.Matches.Values.Any(m => m.FrameIndex > 0), Is.True);
            }
            else
                Assert.That(result.Stack.Dependencies.Values.SelectMany(chain => chain)
                    .Any(s => s.ObjectKind == kind && s.Hits.Count > 0), Is.True);
        }
    }

    private async Task<InspectionResult[]> Inspect(DeadlockGraph graph, string server, ResolutionCache cache)
    {
        var details = new GraphDetails(graph);
        await Get<ProcedureLookup>().InspectAsync(details, cache, server, false, (_, _) => { }, default);
        using var inspection = new InspectionService(Get<ISqlDependencyReader>(), cache, server);
        var results = await inspection.InspectAsync(LockRow.Build(details));
        Assert.That(results, Has.Length.EqualTo(2));
        foreach (var result in results!)
        {
            Assert.That(result.Sources[0].Type, Is.EqualTo(SqlSourceType.SqlServer));
            Assert.That(result.Sources[0].Definition, Is.Not.Empty);
            Assert.That(result.Stack.Matches.Keys.Any(e => e.Pending), Is.True);
        }
        return results;
    }

    [Test, Category("LocalDB")]
    public async Task RestoredDatabaseResolvesKeysRecordsAndDefinitionsInIsolation()
    {
        var graph = Read(Simulation("restorecheck/RestoreCapture.xml")).Single();
        var server = Setting("RestoredServer");
        var database = Setting("RestoredDatabase");
        var mapping = await Get<IDatabaseMappingValidator>().ValidateAsync(server, database,
            graph.Resources.Select(r => ResourceLocator.From(graph, r)).ToArray(), default);
        var session = new ResolutionSession();
        session.Map(graph, "original", mapping);
        Assert.That(session.Select(graph, "original"), Is.EqualTo(server));
        var failures = await Get<KeyLookup>().ResolveAsync(graph, session.Cache, server, false, _ => { }, default);
        Assert.That(failures, Is.Empty);
        Assert.That(session.Cache.Keys(graph, server), Has.Count.EqualTo(2));
        await CheckRecords(graph, server, mapping);
        var results = await Inspect(graph, server, session.Cache);
        foreach (var result in results)
        {
            Assert.That(result.Sources[0].Address?.Database, Is.EqualTo(database));
            Assert.That(result.Sources[0].Address?.ExpectedDatabaseId, Is.EqualTo(mapping.TargetId));
        }
        var address = results[0].Sources[0].Address!;
        Assert.ThrowsAsync<InvalidOperationException>(() => Get<ISqlDefinitionReader>().ReadAsync(
            server, database, address.Schema, address.Name, default, mapping.TargetId + 1));
        session.Unmap(graph);
        session.Select(graph, "original");
        Assert.That(session.Cache.Keys(graph, server), Is.Empty);
    }
}
