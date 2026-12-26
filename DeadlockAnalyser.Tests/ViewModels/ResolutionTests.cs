using DeadlockAnalyser.Core.Caching;
using DeadlockAnalyser.Core.Interfaces;
using DeadlockAnalyser.Core.Models;
using DeadlockAnalyser.Core.Overview;
using DeadlockAnalyser.Core.Resources;
using DeadlockAnalyser.Core.Resources.Keys;
using DeadlockAnalyser.Core.Sources;
using DeadlockAnalyser.ViewModels.Overview;
using DeadlockAnalyser.ViewModels.Sources;
using NUnit.Framework;

namespace DeadlockAnalyser.Tests.ViewModels;

public class ResolutionTests
{
    private static readonly DatabaseMapping Mapping = new("Original", 6, "LocalDB", "Copy", 8);

    private static DeadlockGraph Example() => new(["b"],
        [new("a", "51", null, null, null, [new("Original.dbo.GetOrders", "1", "SELECT * FROM dbo.Orders")]),
         new("b", "52", null, null, null, [new("Original.dbo.GetOrders", "1", "SELECT * FROM dbo.Orders")])],
        [new("keylock", "a", "Original.dbo.Orders", "PK", [new("a", "X", null)], [new("b", "S", "wait")]),
         new("keylock", "b", "Original.dbo.Orders", "PK", [new("b", "X", null)], [new("a", "S", "wait")])]);

    private sealed class Keys(Action<int>? onRead = null) : IKeyRecordReader
    {
        public int Calls { get; private set; }
        public DatabaseMapping? MappingSeen { get; private set; }

        public Task<(KeyCandidate? Key, string Report, Dictionary<string, string> Columns)> ReadAsync(
            string server, string database, DeadlockGraph graph, ResourceLocator target, bool fullRow,
            CancellationToken token, DatabaseMapping? mapping = null)
        {
            MappingSeen = mapping;
            Calls++;
            onRead?.Invoke(Calls);
            return Task.FromResult<(KeyCandidate?, string, Dictionary<string, string>)>((new($"Id = {Calls}"), "", []));
        }
    }

    private sealed class Procedures : ISqlDefinitionReader
    {
        public int Calls;
        public (string Database, int? Id) Target;
        public Task<string> ReadAsync(string server, string database, string schema, string name,
            CancellationToken token, int? expectedId = null)
        {
            Interlocked.Increment(ref Calls);
            Target = (database, expectedId);
            return Task.FromResult("CREATE PROCEDURE dbo.GetOrders AS SELECT * FROM dbo.Orders");
        }
    }

    [Test]
    public void MappingAndKeysStayWithTheSelectedCapture()
    {
        var session = new ResolutionSession();
        var first = Example();
        var second = first with { };
        session.Select(first, "localhost");
        var original = session.Cache;
        session.Map(first, "localhost", Mapping);
        Assert.That(session.Select(first, "localhost"), Is.EqualTo("LocalDB"));
        session.Cache.RememberKey(first, "LocalDB", 1, new("Id = 10"));
        session.Select(second, "localhost");
        Assert.That(session.Cache, Is.SameAs(original));
        session.Select(first, "localhost");
        Assert.That(session.Cache.Keys(first, "LocalDB"), Has.Count.EqualTo(1));
        session.Unmap(first);
        Assert.That(session.Select(first, session.OriginalServer), Is.EqualTo("localhost"));
        Assert.That(session.Cache, Is.SameAs(original));
        Assert.That(session.Cache.Keys(first, "LocalDB"), Is.Empty);
    }

    [Test]
    public async Task RepeatedKeyLookupSkipsExistingValuesAndRetriesFailedReads()
    {
        var graph = Example();
        var cache = new ResolutionCache { Mapping = Mapping };
        var reader = new Keys(call => { if (call == 1) throw new TimeoutException("busy"); });
        var lookup = new KeyLookup(reader);
        Task<List<string>> Resolve() => lookup.ResolveAsync(graph, cache, "LocalDB", false, _ => { }, default);
        Assert.That((await Resolve()).Single(), Does.Contain("R1"));
        Assert.That(await Resolve(), Is.Empty);
        Assert.That(await Resolve(), Is.Empty);
        Assert.That(reader.Calls, Is.EqualTo(3));
        Assert.That(reader.MappingSeen, Is.EqualTo(Mapping));
        Assert.That(cache.Keys(graph, "LocalDB"), Has.Count.EqualTo(2));
    }

    [Test]
    public void LateKeyResultAfterCancellationIsDiscarded()
    {
        var graph = Example();
        var cache = new ResolutionCache();
        using var cancellation = new CancellationTokenSource();
        var reader = new Keys(_ => cancellation.Cancel());
        Assert.ThrowsAsync<OperationCanceledException>(() => new KeyLookup(reader)
            .ResolveAsync(graph, cache, "localhost", false, _ => { }, cancellation.Token));
        Assert.That(cache.Keys(graph, "localhost"), Is.Empty);
    }

    [Test]
    public async Task SharedProcedureIsReadOnceFromTheMappedDatabase()
    {
        var details = new GraphDetails(Example());
        var cache = new ResolutionCache { Mapping = Mapping };
        var reader = new Procedures();
        var service = new ProcedureLookup(reader);
        Task<string> Inspect(bool cached) => service.InspectAsync(details, cache, "LocalDB", cached, (_, _) => { }, default);
        await Inspect(true);
        Assert.That(reader.Calls, Is.Zero);
        await Inspect(false);
        await Inspect(false);
        Assert.That(reader.Calls, Is.EqualTo(1));
        Assert.That(reader.Target, Is.EqualTo(("Copy", 8)));
        Assert.That(FrameSources.Resolve(cache, details.Processes[0], "LocalDB")[0].Definition, Is.Not.Null);
    }

    [Test]
    public async Task ExplicitCapturedSqlAndPastedSqlOverrideAutomaticReads()
    {
        var details = new GraphDetails(Example());
        var cache = new ResolutionCache();
        var reader = new Procedures();
        var pasted = SqlSource.Paste("SELECT * FROM dbo.Orders");
        cache.SelectSource(details.Processes[0].Process, 0, SqlSource.Captured);
        cache.SelectSource(details.Processes[1].Process, 0, pasted);
        await new ProcedureLookup(reader).InspectAsync(details, cache, "localhost", false, (_, _) => { }, default);
        Assert.That(reader.Calls, Is.Zero);
        Assert.That(FrameSources.Resolve(cache, details.Processes[0], "localhost")[0], Is.EqualTo(SqlSource.Captured));
        Assert.That(FrameSources.Resolve(cache, details.Processes[1], "localhost")[0], Is.EqualTo(pasted));
    }

    private sealed class DelayedProcedure : ISqlDefinitionReader
    {
        public TaskCompletionSource Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource<string> Result { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public Task<string> ReadAsync(string server, string database, string schema, string name,
            CancellationToken token, int? expectedId = null)
        {
            Started.TrySetResult();
            return Result.Task;
        }
    }

    [Test]
    public async Task SwitchingDuringRefreshDiscardsTheLateDefinitionAndPreservesNewKeys()
    {
        var source = Example();
        var next = Example();
        var cache = new ResolutionCache();
        var reader = new DelayedProcedure();
        var model = new OverviewResolutionViewModel(new(new Keys()), new(reader));
        cache.RememberKey(next, "other", 1, new("Id = 42"));
        model.Select(new(source), source, cache, "local");
        var refresh = model.RefreshAsync();
        await reader.Started.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.That(model.CanRefresh, Is.False);
        model.Select(new(next), next, cache, "other");
        reader.Result.SetResult("SELECT 123");
        await refresh;
        Assert.That(model.Values.Single().Value.Value, Is.EqualTo("Id = 42"));
        Assert.That(model.ProcedureStatus, Is.Empty);
        Assert.That(model.CanRefresh, Is.True);
        Assert.That(cache.Definition("local", "Original", "dbo", "GetOrders"), Is.Null);
    }

    [Test]
    public async Task CancellingKeysKeepsCompletedResultsAndDoesNotCancelProcedureMatching()
    {
        var source = Example();
        var reader = new DelayedProcedure();
        OverviewResolutionViewModel model = null!;
        var keys = new Keys(call => { if (call == 2) model.CancelKeys(); });
        model = new(new(keys), new(reader));
        model.Select(new(source), source, new(), "local");
        var work = model.RefreshAsync();
        await reader.Started.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.That(model.Values.Keys, Is.EquivalentTo(new[] { 1 }));
        Assert.That(model.ReadingKeys, Is.False);
        Assert.That(model.Busy, Is.True);
        Assert.That(model.KeyStatus, Does.Contain("cancelled"));
        reader.Result.SetResult("CREATE PROCEDURE dbo.GetOrders AS SELECT * FROM dbo.Orders");
        await work;
        Assert.That(model.Busy, Is.False);
        Assert.That(model.ProcedureStatus, Does.Contain("Procedure matches"));
        await model.ResolveAsync();
        Assert.That(keys.Calls, Is.EqualTo(3));
        Assert.That(model.CanResolve, Is.False);
    }

    [Test]
    public async Task ChangingServerDuringKeyReadCannotPublishOldKeysOrProgress()
    {
        var source = Example();
        var cache = new ResolutionCache();
        OverviewResolutionViewModel model = null!;
        var keys = new Keys(_ => model.Select(new(source), source, cache, "other"));
        model = new(new(keys), new(new Procedures()));
        model.Select(new(source), source, cache, "local");
        int publications = 0;
        model.KeysChanged += () => publications++;
        await model.ResolveAsync();
        Assert.That(publications, Is.Zero);
        Assert.That(cache.Keys(source, "local"), Is.Empty);
        Assert.That(model.Values, Is.Empty);
        Assert.That(model.KeyStatus, Does.Not.Contain("cancelled"));
        Assert.That(model.Busy, Is.False);
    }

    [Test]
    public async Task FailedLookupRestoresControlsAndRetryPublishesANewSnapshot()
    {
        var source = Example();
        var reader = new Keys(call => { if (call == 2) throw new IOException("connection lost"); });
        var model = new OverviewResolutionViewModel(new(reader), new(new Procedures()));
        model.Select(new(source), source, new(), "local");
        await model.ResolveAsync();
        Assert.That(model.KeyStatus, Does.Contain("connection lost"));
        Assert.That(model.CanRefresh, Is.True);
        var before = model.Values;
        await model.ResolveAsync();
        Assert.That(before, Has.Count.EqualTo(1));
        Assert.That(model.Values, Has.Count.EqualTo(2));
    }
}
