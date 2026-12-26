using DeadlockAnalyser.Core.Caching;
using DeadlockAnalyser.Core.Cycles;
using DeadlockAnalyser.Core.DeadlockWalkthrough;
using DeadlockAnalyser.Core.Models;
using DeadlockAnalyser.Core.Overview;
using DeadlockAnalyser.Core.Resources.Keys;
using DeadlockAnalyser.Core.Resources;
using NUnit.Framework;

namespace DeadlockAnalyser.Tests.Resources.Keys;

public class KeyLockTests
{
    private static Participant Worker(string id, string wait) =>
        new(id, "51", null, null, null, [])
        {
            Attributes = new Dictionary<string, string> { ["waitresource"] = wait }
        };

    private static Resource Key(params string[] waiters) =>
        new("keylock", "key", "Test.dbo.T", "PK_T", [],
            waiters.Select(w => new LockRequest(w, "X", "wait")).ToArray())
        {
            Attributes = new Dictionary<string, string> { ["dbid"] = "5", ["hobtid"] = "72057594000000000" }
        };

    [Test]
    public void TwoKeysOnOneIndexUseTheirOwnWaiters()
    {
        var graph = new DeadlockGraph([], [
            Worker("a", "KEY: 5:72057594000000000 (111111111111)"),
            Worker("b", "KEY: 5:72057594000000000 (ABCDEF123456)")], [Key("a"), Key("b")]);
        var rows = new GraphDetails(graph).Resources;
        Assert.That(rows[0].KeyLabel(null), Is.EqualTo("Hash  111111111111"));
        Assert.That(rows[1].KeyLabel(null), Is.EqualTo("Hash  abcdef123456"));
        Assert.That(rows[1].KeyLabel("Id = 2"), Is.EqualTo("Id = 2"));
        Assert.That(rows[0].ObjectTitle, Is.EqualTo("T"));
        Assert.That(rows[0].ObjectContext, Is.EqualTo("Database  Test   ·   Schema  dbo"));
        Assert.That(graph.Resources.Select(r => KeyLock.Hash(graph, ResourceLocator.From(graph, r))),
            Is.EqualTo(new[] { "111111111111", "abcdef123456" }));
    }

    [TestCase("")]
    [TestCase("KEY: 6:72057594000000000 (111111111111)")]
    [TestCase("KEY: 5:72057594000000001 (111111111111)")]
    [TestCase("KEY: 5:72057594000000000 (abc)")]
    [TestCase("PAGE: 5:1:23")]
    public void RejectsInvalidOrUnrelatedWaits(string wait)
    {
        var graph = new DeadlockGraph([], [Worker("a", wait)], [Key("a")]);
        Assert.That(new GraphDetails(graph).Resources[0].KeyLabel(null), Is.Null);
        Assert.That(KeyLock.Hash(graph, ResourceLocator.From(graph, graph.Resources[0])), Is.Null);
    }

    [Test]
    public void ConflictingWaiterHashesAreAmbiguous()
    {
        var graph = new DeadlockGraph([], [
            Worker("a", "KEY: 5:72057594000000000 (111111111111)"),
            Worker("b", "KEY: 5:72057594000000000 (222222222222)")], [Key("a", "b")]);
        Assert.That(new GraphDetails(graph).Resources[0].KeyLabel(null), Is.Null);
        Assert.That(KeyLock.Hash(graph, ResourceLocator.From(graph, graph.Resources[0])), Is.Null);
    }

    [Test]
    public void OverviewKeepsDistinctKeysOnBothSidesOfTheWalkthrough()
    {
        var a = Key("a") with { Owners = [new("b", "X", null)] };
        var b = Key("b") with { Owners = [new("a", "X", null)] };
        var graph = new GraphDetails(new DeadlockGraph(["a"], [Worker("a", ""), Worker("b", "")], [a, b]));
        var path = CycleList.Build(graph).Paths.Single();
        var values = new Dictionary<int, KeyCandidate> { [1] = new("Id = 1"), [2] = new("Id = 2") };
        var rows = LockRow.Build(graph, path, values);
        var steps = WalkthroughStep.Build(rows);
        for (int i = 0; i < steps.Length; i++)
        {
            var visible = WalkthroughStep.Reveal(rows, steps, i).SelectMany(r => r.Held.Concat(r.Requested)).ToArray();
            Assert.That(visible, Has.Length.EqualTo(i + 1));
            Assert.That(visible.All(e => e.Candidate == values[e.Number]), Is.True);
        }
        Assert.That(rows[0].Held.Single().KeyValue, Is.EqualTo(rows[1].Requested.Single().KeyValue));
        Assert.That(rows[1].Held.Single().KeyValue, Is.EqualTo(rows[0].Requested.Single().KeyValue));
        Assert.That(LockRow.Build(graph).SelectMany(r => r.Held.Concat(r.Requested)).All(e => e.KeyValue == null), Is.True);
    }
    [Test]
    public void DuplicateClusteredValuesKeepTheirOwnHashesOnBothSides()
    {
        var graph = new DeadlockGraph([], [
            Worker("a", "KEY: 5:72057594000000000 (111111111111)"),
            Worker("b", "KEY: 5:72057594000000000 (222222222222)")],
            [Key("a") with { Owners = [new("b", "X", null)] },
             Key("b") with { Owners = [new("a", "X", null)] }]);
        var details = new GraphDetails(graph);
        var cache = new ResolutionCache();
        foreach (var item in details.Resources)
            cache.RememberKey(graph, "local", item.Number, new("CustomerId = 42", item.KeyHash, true));
        var rows = LockRow.Build(details, keyValues: cache.Keys(graph, "local"));
        foreach (var row in rows)
        {
            var held = row.Held.Single();
            var wait = row.Requested.Single();
            Assert.That(held.KeyValue, Is.EqualTo(wait.KeyValue));
            Assert.That(held.Candidate, Is.Not.EqualTo(wait.Candidate));
            Assert.That(held.Candidate!.Note, Is.EqualTo($"Non-unique key · Hash {held.Resource.KeyHash}"));
            Assert.That(wait.Candidate!.Hash, Is.EqualTo(wait.Resource.KeyHash));
        }
    }

    [Test]
    public void SecondaryKeyShowsHashWithoutClusteredWarning()
    {
        var key = new KeyCandidate("OrderNo = 101 · CustomerId = 42", "36612b00b9a8");
        Assert.That(key.Note, Is.EqualTo("Hash 36612b00b9a8"));
        Assert.That(new KeyCandidate("OrderId = 1").Note, Is.Null);
    }

    private static ResourceDetails Heap(params string[] waits)
    {
        var workers = waits.Select((wait, i) => Worker($"w{i}", wait)).ToArray();
        var rid = new Resource("ridlock", "r", "Test.dbo.T", null, [],
            workers.Select(w => new LockRequest(w.Id, "S", "wait")).ToArray())
        {
            Attributes = new Dictionary<string, string>
            {
                ["dbid"] = "5", ["fileid"] = "1", ["pageid"] = "42", ["associatedObjectId"] = "123"
            }
        };
        return new GraphDetails(new DeadlockGraph([], workers, [rid])).Resources.Single();
    }

    [TestCase("RID: 5:1:42:0", "1:42:0")]
    [TestCase("RID: 5:1:42:7", "1:42:7")]
    [TestCase("RID: 6:1:42:7", null)]
    [TestCase("RID: 5:2:42:7", null)]
    [TestCase("RID: 5:1:43:7", null)]
    [TestCase("RID: 5:1:42", null)]
    [TestCase("RID: 5:1:42:-1", null)]
    [TestCase("RID: 5:1:42:65536", null)]
    [TestCase("PAGE: 5:1:42", null)]
    public void HeapSlotRequiresMatchingPhysicalAddress(string wait, string? expected)
    {
        var item = Heap(wait);
        Assert.That(item.Rid, Is.EqualTo(expected));
        Assert.That(item.HasPage, Is.True);
        if (expected != null) Assert.That(item.Label, Does.EndWith($"RID {expected}"));
    }

    [Test]
    public void ConflictingHeapSlotsFallBackToPage()
    {
        var item = Heap("RID: 5:1:42:1", "RID: 5:1:42:2");
        Assert.That(item.Rid, Is.Null);
        Assert.That(item.CanOpen, Is.True);
    }
}
