using DeadlockAnalyser.Core;
using NUnit.Framework;

namespace DeadlockAnalyser.Tests;

public class CycleTests
{
    private static Resource Wait(string waiter, string owner, string type = "keylock") =>
        new(type, null, null, null, [new(owner, null, null)], [new(waiter, null, null)]);

    private static GraphDetails Graph(params Resource[] resources) =>
        new(new DeadlockGraph(["a"], new[] { "a", "b", "c", "d" }
            .Select(id => new Participant(id, "42", null, null, null, [])).ToArray(), resources));

    [Test]
    public void TracesMixedCycleWithoutIncludingBranches()
    {
        var graph = Graph(Wait("a", "b"), Wait("b", "c", "exchangeEvent"),
            Wait("c", "a"), Wait("d", "a"), Wait("a", "missing"));
        var links = DependencyCycles.Find(graph);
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
        var links = DependencyCycles.Find(graph);
        Assert.That(links, Has.Count.EqualTo(4));
        Assert.That(links.Any(q => q.Request.ProcessId == "c"), Is.False);
    }

    [Test]
    public void ConversionAndOpenChainAreNotCycles()
    {
        var graph = Graph(Wait("a", "a"), Wait("b", "a"), Wait("c", "b"));
        Assert.That(DependencyCycles.Find(graph), Is.Empty);
    }

    [Test]
    public void FindsBothCyclesAndExcludesOneWayBridge()
    {
        var graph = Graph(Wait("a", "b"), Wait("b", "a"), Wait("c", "d"),
            Wait("d", "c"), Wait("a", "d"));
        var links = DependencyCycles.Find(graph);
        Assert.That(links, Has.Count.EqualTo(8));
        Assert.That(graph.Resources.Last().Requests.Any(links.Contains), Is.False);
    }
}
