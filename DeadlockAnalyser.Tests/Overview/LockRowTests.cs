using DeadlockAnalyser.Core.Cycles;
using DeadlockAnalyser.Core.DeadlockWalkthrough;
using DeadlockAnalyser.Core.Models;
using DeadlockAnalyser.Core.Overview;
using NUnit.Framework;

namespace DeadlockAnalyser.Tests.Overview;

public class LockRowTests
{
    private static GraphDetails Example()
    {
        var workers = new[] { "a", "b", "c" }.Select(id =>
            new Participant(id, "52", null, null, "SELECT 1", [])).ToArray();
        var page = new Resource("pagelock", "p", "dbo.T", null,
            [new("a", "IX", null), new("c", "S", "convert")], [new("b", "S", "wait")])
            { Attributes = new Dictionary<string, string> { ["fileid"] = "1", ["pageid"] = "456" } };
        var key = new Resource("keylock", "k", "dbo.U", "PK_U",
            [new("b", "X", null)], [new("a", "S", "wait")]);
        return new(new(["b"], workers, [page, key]));
    }

    [Test]
    public void ShowsPageAndModeAndKeepsQueuedEntriesOutOfHeldLocks()
    {
        var graph = Example();
        var rows = LockRow.Build(graph);
        Assert.That(rows[0].Worker.IsVictim, Is.True);
        Assert.That(rows[0].Preview, Is.EqualTo("SELECT 1"));
        Assert.That(rows[0].Requested.Single().Location, Does.Contain("1:456"));
        Assert.That(rows[0].Held.Single().Mode, Is.EqualTo("X"));
        Assert.That(rows[2].Held, Is.Empty);
        Assert.That(rows[2].Requested.Single().Location, Does.Contain("Conversion"));
        Assert.That(WaitRow.Build(graph).Single(r => r.Worker.Process.Id == "c").Held, Is.EqualTo("None reported"));
    }

    [Test]
    public void InspectionTitlesIdentifyPagesAndObjectsForBothLockRoles()
    {
        var rows = LockRow.Build(Example());
        Assert.That(rows[1].Held.Single().InspectionTitle, Is.EqualTo("R1 Page Lock (1:456) - Held - IX"));
        Assert.That(rows[0].Requested.Single().InspectionTitle, Is.EqualTo("R1 Page Lock (1:456) - Requested - S"));
        Assert.That(rows[0].Held.Single().InspectionTitle, Is.EqualTo("R2 Key Lock (k) - Held - X"));
        Assert.That(rows[1].Requested.Single().InspectionTitle, Is.EqualTo("R2 Key Lock (k) - Requested - S"));
        var key = rows[0].Held.Single() with { Candidate = new("StampRef = 4") };
        Assert.That(key.InspectionTitle, Is.EqualTo("R2 Key Lock (StampRef = 4) - Held - X"));
        var table = new Resource("objectlock", "t", "TestDb.dbo.Stamp", null, [new("a", "IX", null)], []);
        var graph = new GraphDetails(new([], [new("a", "52", null, null, "", [])], [table]));
        Assert.That(LockRow.Build(graph).Single().Held.Single().InspectionTitle,
            Is.EqualTo("R1 Table Lock (dbo.Stamp) - Held - IX"));
    }

    [Test]
    public void MissingKeyLockIdFallsBackToObjectName()
    {
        var resource = new Resource("keylock", null, "TestDb.dbo.Stamp", null, [new("a", "X", null)], []);
        var graph = new GraphDetails(new([], [new("a", "52", null, null, "", [])], [resource]));
        Assert.That(LockRow.Build(graph).Single().Held.Single().InspectionTitle,
            Is.EqualTo("R1 Key Lock (dbo.Stamp) - Held - X"));
    }

    [Test]
    public void CycleStartsAtVictimAndExcludesUnrelatedOwner()
    {
        var graph = Example();
        var rows = LockRow.Build(graph, CycleList.Build(graph).Paths.Single());
        Assert.That(rows.Select(r => r.Worker.Process.Id), Is.EqualTo(new[] { "b", "a" }));
        Assert.That(rows[0].Requested.Single().PeerSummary, Does.Not.Contain("queued"));
        Assert.That(rows[0].Requested.Single().Reference, Is.EqualTo(rows[1].Held.Single().Reference));
        Assert.That(rows[1].Requested.Single().Reference, Is.EqualTo(rows[0].Held.Single().Reference));
    }
    [Test]
    public void WalkthroughRevealsOwnersBeforeWaitersAndCanGoBack()
    {
        var graph = Example();
        var rows = LockRow.Build(graph, CycleList.Build(graph).Paths.Single());
        var steps = WalkthroughStep.Build(rows);
        Assert.That(steps.Select(s => s.WorkerIndex), Is.EqualTo(new[] { 0, 1, 0, 1 }));
        Assert.That(steps.Select(s => s.Entry.Link.Role), Is.EqualTo(new[] { "Owner", "Owner", "Waiter", "Waiter" }));
        foreach (var i in new[] { 0, 1, 2, 3, 2, 0 })
        {
            var revealed = WalkthroughStep.Reveal(rows, steps, i);
            Assert.That(revealed.Count(r => r.ShowVictim), Is.EqualTo(i == steps.Length - 1 ? 1 : 0));
            Assert.That(revealed.Single(r => r.Worker.IsVictim).ShowVictim, Is.EqualTo(i == steps.Length - 1));
            var visible = revealed.SelectMany(r => r.Held.Concat(r.Requested)).ToArray();
            Assert.That(visible, Has.Length.EqualTo(i + 1));
            Assert.That(visible.Single(e => e.IsCurrent).Link, Is.SameAs(steps[i].Entry.Link));
        }
        Assert.That(rows.All(r => r.Requested.Length == 1 && r.Held.Length == 1), Is.True);
    }

    [Test]
    public void ProcessPreviewFallsBackToInputBuffer()
    {
        var process = Example().Processes.First();
        Assert.That(process.Preview, Is.EqualTo("SELECT 1"));
        Assert.That(process.DisplayProcedure, Is.EqualTo("SQL batch"));
    }
}
