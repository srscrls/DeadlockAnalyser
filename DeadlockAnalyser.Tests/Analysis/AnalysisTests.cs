using DeadlockAnalyser.Core.Analysis;
using DeadlockAnalyser.Core.Cycles;
using DeadlockAnalyser.Core.Models;
using DeadlockAnalyser.Core.Overview;
using NUnit.Framework;

namespace DeadlockAnalyser.Tests.Analysis;

public class AnalysisTests
{
    private static CycleAnalysis Report(string ownerMode, string? ownerType, string waiterType)
    {
        var workers = new[] { "p1", "p2" }.Select(id =>
            new Participant(id, "57", null, null, null, [])).ToArray();
        var key = new Resource("keylock", "key1", "dbo.Orders", "IX_Order",
            [new("p1", ownerMode, ownerType)], [new("p2", "S", waiterType)]);
        var exchange = new Resource("exchangeEvent", "pipe", null, null,
            [new("p2", null, null)], [new("p1", null, null)])
            { Attributes = new Dictionary<string, string> { ["nodeId"] = "17", ["WaitType"] = "e_waitPipeGetRow" } };
        var graph = new GraphDetails(new(["p2"], workers, [key, exchange]));
        return CycleAnalysis.Analyse(CycleList.Build(graph).Paths.Single());
    }

    [Test]
    public void ConnectsPlanAndResourceEvidence()
    {
        var report = Report("X", null, "wait");
        Assert.That(report.Explanation, Does.Contain("shared read").And.Contain("Victim on this path"));
        Assert.That(report.Evidence, Does.Contain("IX_Order").And.Contain("e_waitPipeGetRow"));
        Assert.That(report.Recommendations, Does.Contain("17").And.Contain("writer"));
    }

    [Test]
    public void QueuedOwnerDoesNotImplyGrantedExclusiveLock()
    {
        var report = Report("X", "wait", "convert");
        Assert.That(report.Explanation, Does.Contain("Queue order").And.Not.Contain("shared read"));
        Assert.That(report.Recommendations, Does.Contain("conversion"));
        Assert.That(report.Evidence, Does.Contain("X (wait)"));
    }
}
