using DeadlockAnalyser.Core.Cycles;
using DeadlockAnalyser.Core.DeadlockWalkthrough;
using DeadlockAnalyser.Core.Models;
using DeadlockAnalyser.Core.Overview;
using NUnit.Framework;

namespace DeadlockAnalyser.Tests.DeadlockWalkthrough;

public class WalkthroughSequenceTests
{
    [TestCase(2, false, true)]
    [TestCase(2, true, false)]
    [TestCase(3, false, false)]
    [TestCase(3, true, false)]
    public void ModalEligibilityUsesTheWholeReport(int count, bool exchange, bool expected)
    {
        var workers = Enumerable.Range(0, count).Select(i =>
            new Participant($"p{i}", $"{50+i}", null, null, null, [])).ToArray();
        var resources = new List<Resource>
        {
            new("keylock", "a", "dbo.T", null, [new("p0", "X", null)], [new("p1", "S", "wait")]),
            new("keylock", "b", "dbo.T", null, [new("p1", "X", null)], [new("p0", "S", "wait")])
        };
        if (exchange) resources.Add(new("exchangeEvent", "ex", null, null, [], []));
        var graph = new GraphDetails(new([], workers, resources.ToArray()));
        Assert.That(CycleList.Build(graph).Paths.Single(), Has.Length.EqualTo(2));
        Assert.That(WalkthroughSequence.SupportsModal(graph), Is.EqualTo(expected));
    }

    private static WalkthroughSequence Cycle(int count, string type = "keylock")
    {
        var workers = Enumerable.Range(0, count).Select(i =>
            new Participant($"p{i}", $"{50+i}", null, null, null, [])).ToArray();
        var resources = workers.Select((worker, i) =>
            new Resource(type, $"r{i}", "dbo.T", null,
                [new(workers[(i+1)%count].Id, "IX", null)], [new(worker.Id, "S", "convert")])).ToArray();
        var graph = new GraphDetails(new(["p1"], workers, resources));
        return new(LockRow.Build(graph, CycleList.Build(graph).Paths.Single()));
    }

    [Test]
    public void OutcomeIsSeparateAndReversible()
    {
        var walk = Cycle(2);
        Assert.That(walk.Count, Is.EqualTo(5));
        foreach (int step in new[] { 0, 1, 2, 3, 4, 3, 0 })
        {
            Assert.That(walk.Pair(step), Is.EqualTo((0, 1)));
            Assert.That(walk.Owner(0, step), Is.Not.Null);
            Assert.That(walk.Owner(1, step) != null, Is.EqualTo(step >= 1));
            Assert.That(walk.Wait(0, step) != null, Is.EqualTo(step >= 2));
            Assert.That(walk.Wait(1, step) != null, Is.EqualTo(step >= 3));
            Assert.That(walk.IsVictim(0, step), Is.EqualTo(step == 4));
            Assert.That(walk.IsVictim(1, step), Is.False);
        }
    }

    [Test]
    public void LargerCycleFollowsCurrentWaiterToItsBlocker()
    {
        var walk = Cycle(3);
        for (int i = 0; i < 3; i++)
        {
            var (left,right) = walk.Pair(3+i);
            Assert.That(left, Is.EqualTo(i));
            Assert.That(walk.Wait(left, 3+i)!.Number, Is.EqualTo(walk.Owner(right, 3+i)!.Number));
        }
        Assert.That(walk.Pair(walk.Outcome), Is.EqualTo((0,1)));
    }

    [Test]
    public void ConversionAndExchangeDescriptionsUseTheReportedResourceType()
    {
        Assert.That(Cycle(2, "pagelock").Explain(2).Detail, Does.Contain("convert to S"));
        Assert.That(Cycle(2, "exchangeEvent").Explain(2).Detail, Does.Contain("owns the exchange"));
    }

    [Test]
    public void TwoConversionsOnOneKeyKeepBothDependencies()
    {
        var resource = new Resource("keylock", "key", "dbo.T", null,
            [new("a","S",null), new("b","S",null)], [new("a","X","convert"), new("b","X","convert")]);
        var graph = new GraphDetails(new([], [new("a","55",null,null,null,[]), new("b","56",null,null,null,[])], [resource]));
        var walk = new WalkthroughSequence(LockRow.Build(graph, CycleList.Build(graph).Paths.Single()));
        Assert.That(walk.Wait(0,3)!.Mode, Is.EqualTo("X"));
        Assert.That(walk.Wait(1,3)!.Mode, Is.EqualTo("X"));
        Assert.That(walk.Owner(0,3)!.Mode, Is.EqualTo("S"));
        Assert.That(walk.Explain(4).Detail, Does.Contain("No victim"));
    }
}
