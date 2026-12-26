using DeadlockAnalyser.Core.Cycles;
using DeadlockAnalyser.Core.DeadlockWalkthrough;
using DeadlockAnalyser.Core.Models;
using DeadlockAnalyser.Core.Overview;
using NUnit.Framework;

namespace DeadlockAnalyser.Tests.Cycles;

public class CycleTests
{
    private static Resource Wait(string waiter, string owner, string type = "keylock") =>
        new(type, null, null, null, [new(owner, null, null)], [new(waiter, null, null)]);

    private static GraphDetails Graph(params Resource[] resources) =>
        new(new DeadlockGraph(["a"], new[] { "a", "b", "c", "d" }
            .Select(id => new Participant(id, "42", null, null, null, [])).ToArray(), resources));

    private static HashSet<RequestDetails> CycleLinks(GraphDetails graph) =>
        CycleList.Build(graph).Paths.SelectMany(path => path)
            .SelectMany(step => new[] { step.Waiter, step.Owner })
            .ToHashSet<RequestDetails>(ReferenceEqualityComparer.Instance);

    [Test]
    public void TracesMixedCycleWithoutIncludingBranches()
    {
        var graph = Graph(Wait("a", "b"), Wait("b", "c", "exchangeEvent"),
            Wait("c", "a"), Wait("d", "a"), Wait("a", "missing"));
        var links = CycleLinks(graph);
        Assert.That(links, Has.Count.EqualTo(6));
        Assert.That(graph.Resources.Take(3).SelectMany(r => r.Requests).All(links.Contains), Is.True);
    }

    [Test]
    public void OnlyHighlightsOwnersWithAReturnPath()
    {
        var exchange = Wait("a", "b", "exchangeEvent") with
        {
            Owners = [new("b", null, null), new("c", null, null)]
        };
        var graph = Graph(exchange, Wait("b", "a"));
        var links = CycleLinks(graph);
        Assert.That(links, Has.Count.EqualTo(4));
        Assert.That(links.Any(q => q.Request.ProcessId == "c"), Is.False);
    }

    [Test]
    public void ConversionAndOpenChainAreNotCycles()
    {
        var graph = Graph(Wait("a", "a"), Wait("b", "a"), Wait("c", "b"));
        Assert.That(CycleLinks(graph), Is.Empty);
    }

    [Test]
    public void FindsBothCyclesAndExcludesOneWayBridge()
    {
        var graph = Graph(Wait("a", "b"), Wait("b", "a"), Wait("c", "d"),
            Wait("d", "c"), Wait("a", "d"));
        var links = CycleLinks(graph);
        Assert.That(links, Has.Count.EqualTo(8));
        Assert.That(graph.Resources.Last().Requests.Any(links.Contains), Is.False);
    }

    [Test]
    public void SameKeyConversionsProduceOneWalkthroughWithBothWaits()
    {
        var key = new Resource("keylock", "key1", "dbo.T", "PK_T",
            [new("a", "S", null), new("b", "S", null)],
            [new("a", "X", "convert"), new("b", "X", "convert")]);
        var graph = Graph(key);
        Assert.That(CycleLinks(graph), Has.Count.EqualTo(4));
        var cycles = CycleList.Build(graph);
        Assert.That(cycles.Paths, Has.Count.EqualTo(1));
        var path = cycles.Paths.Single();
        Assert.That(path.Select(s => (s.Waiter.Request.ProcessId, s.Owner.Request.ProcessId)),
            Is.EqualTo(new[] { ("a", "b"), ("b", "a") }));
        var steps = WalkthroughStep.Build(LockRow.Build(graph, path));
        Assert.That(steps.Select(s => s.Entry.Mode), Is.EqualTo(new[] { "S", "S", "X", "X" }));
        Assert.That(steps.All(s => s.Entry.Number == 1), Is.True);
    }
}
