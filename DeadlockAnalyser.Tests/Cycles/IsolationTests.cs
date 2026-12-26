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
        var rows = LockRow.Build(graph);
        Assert.That(rows[0].Held.Select(e => (e.Mode, e.Name)), Is.EqualTo(new[] { ("X", "dbo.T"), ("X", "dbo.T") }));
        Assert.That(rows[1].Requested.All(e => e.Mode == "S" && e.Resource.Detail == "IX_T"), Is.True);
        Assert.That(rows[0].Requested.Single().Exchange, Is.True);
        Assert.That(rows[0].Duration, Is.EqualTo("Wait unknown"));
    }
}
