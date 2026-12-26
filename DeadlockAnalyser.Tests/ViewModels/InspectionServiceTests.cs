using DeadlockAnalyser.Core.Caching;
using DeadlockAnalyser.Core.Interfaces;
using DeadlockAnalyser.Core.Overview;
using DeadlockAnalyser.Core.Sources;
using DeadlockAnalyser.ViewModels.Inspection;
using NUnit.Framework;

namespace DeadlockAnalyser.Tests.ViewModels;

public class InspectionServiceTests
{
    private const string Query = "SELECT * FROM dbo.V";
    private static LockRow Row() => new(new(new("p", "51", null, null, null,
        [new("Db.dbo.P", "1", Query)]), false), [],
        [new(1, new(new("keylock", "r", "Db.dbo.T", null, [], []), []),
            new(new("p", "S", "wait"), "Waiter", null, null))]);

    private sealed class Reader : ISqlDependencyReader
    {
        public readonly TaskCompletionSource Started = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public readonly TaskCompletionSource Release = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public int Calls;
        public async Task<Dictionary<string, SqlSource>> DependenciesAsync(string server, string database,
            string schema, string name, CancellationToken token, int? expectedId = null, string? captured = null)
        {
            Interlocked.Increment(ref Calls);
            Started.TrySetResult();
            await Release.Task.WaitAsync(token);
            return new() { ["Db.dbo.V"] = SqlSource.FromServer(new("server", "Db", "dbo", "V"), "CREATE VIEW dbo.V AS SELECT * FROM dbo.T") };
        }
    }

    private static ResolutionCache Cache()
    {
        var cache = new ResolutionCache();
        cache.Remember("server", "Db", "dbo", "P", "CREATE PROC dbo.P AS " + Query);
        return cache;
    }

    [Test]
    public async Task RapidNavigationReusesPendingInspectionAndOnlyPublishesLatest()
    {
        var row = Row();
        var reader = new Reader();
        using var service = new InspectionService(reader, Cache(), "server");
        var first = service.InspectAsync(row);
        await reader.Started.Task.WaitAsync(TimeSpan.FromSeconds(5));
        var latest = service.InspectAsync(row);
        reader.Release.SetResult();
        Assert.That(await first, Is.Null);
        var result = (await latest)!.Single();
        Assert.That(reader.Calls, Is.EqualTo(1));
        var entry = row.Requested.Single();
        var step = result.Stack.Dependencies[entry].Single();
        var view = StatementView.ForDependency(step, entry);
        Assert.That(view.Sql.Text[view.Focus..], Does.StartWith("dbo.T"));
    }

    [Test]
    public async Task ChangingSourceCannotPublishOldDefinition()
    {
        var row = Row();
        var reader = new Reader();
        var cache = Cache();
        using var service = new InspectionService(reader, cache, "server");
        var previous = service.InspectAsync(row);
        await reader.Started.Task.WaitAsync(TimeSpan.FromSeconds(5));
        cache.SelectSource(row.Worker.Process, 0, SqlSource.Captured);
        service.Invalidate(row);
        var current = (await service.InspectAsync(row))!.Single();
        reader.Release.SetResult();
        Assert.That(await previous, Is.Null);
        Assert.That(current.Sources[0], Is.EqualTo(SqlSource.Captured));
        Assert.That(current.Stack.Sources[0].Text, Is.EqualTo(Query));
    }

    [TestCase(true)]
    [TestCase(false)]
    public async Task ClosingOrChangingCycleCancelsPendingReads(bool close)
    {
        var reader = new Reader();
        using var service = new InspectionService(reader, Cache(), "server");
        var job = service.InspectAsync(Row());
        await reader.Started.Task.WaitAsync(TimeSpan.FromSeconds(5));
        if (close) service.Dispose();
        else service.Reset();
        Assert.That(await job.WaitAsync(TimeSpan.FromSeconds(5)), Is.Null);
    }

    [Test]
    public async Task MetadataTimeoutKeepsCapturedStatementAvailable()
    {
        var reader = new Reader();
        reader.Release.SetException(new TimeoutException());
        using var service = new InspectionService(reader, Cache(), "server");
        var frame = (await service.InspectAsync(Row()))!.Single().Stack.Sources[0];
        Assert.That(frame.Status, Does.Contain("Dependency metadata unavailable"));
        Assert.That(frame.Text, Does.Contain(Query));
    }
}
