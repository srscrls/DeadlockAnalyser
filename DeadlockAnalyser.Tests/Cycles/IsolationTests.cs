using DeadlockAnalyser.Core.Cycles;
using DeadlockAnalyser.Core.Models;
using DeadlockAnalyser.Core.Overview;
using NUnit.Framework;

namespace DeadlockAnalyser.Tests.Cycles;

public class IsolationTests
{
    [Test]
    public void RepeatedOwnersDoNotDuplicatePathsButDifferentResourcesDo()
    {
        Participant[] workers = new[] { "a", "b" }.Select(id => new Participant(id, "1", null, null, null, [])).ToArray();
        var first = new Resource("keylock", "one", "dbo.T", "IX_T",
            [new("a", "X", null), new("a", "X", null)], [new("b", "S", null)]);
        var second = new Resource("exchangeEvent", "two", null, null, [new("b", null, null)], [new("a", null, null)]);
        var graph = new GraphDetails(new([], workers, [first, second, first with { Id = "three" }]));
        var cycles = CycleList.Build(graph);
        Assert.That(cycles.Paths, Has.Count.EqualTo(2));
        Assert.That(cycles.Paths.All(p => p.Length == 2), Is.True);
        Assert.That(CycleList.Build(graph, 1).Truncated, Is.True);
        var rows = WaitRow.Build(graph);
        Assert.That(rows[0].Held, Does.Contain("X (Exclusive)").And.Contain("dbo.T"));
        Assert.That(rows[1].Waiting, Does.Contain("S (Shared)").And.Contain("IX_T"));
        Assert.That(rows[0].Waiting, Does.Contain("Exchange"));
        Assert.That(rows[0].Milliseconds, Is.Null);
    }
}
