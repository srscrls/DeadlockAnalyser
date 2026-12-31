using DeadlockAnalyser.Core.Caching;
using DeadlockAnalyser.Core.Cycles;
using DeadlockAnalyser.Core.Interfaces;
using DeadlockAnalyser.Core.Models;
using DeadlockAnalyser.Core.Overview;
using DeadlockAnalyser.Core.Resources.Keys;
using DeadlockAnalyser.Core.Sources;
using DeadlockAnalyser.ViewModels.DeadlockWalkthrough;
using NUnit.Framework;

namespace DeadlockAnalyser.Tests.ViewModels;

public class WalkthroughViewModelTests
{
    [Test]
    public async Task InsertAndEarlierUpdateAppearOnBothHeldCards()
    {
        const string insert = "INSERT INTO dbo.Stamp SELECT Id FROM dbo.Other WHERE Flag IS NULL";
        const string sql = "CREATE PROC dbo.P AS\nUPDATE s SET Id=1 FROM dbo.Stamp s;\n" + insert;
        Participant Worker(string id) => new(id, id, null, null, null, [new("Db.dbo.P", "4", insert[..^1])]);
        Resource Key(string id, string owner, string waiter) => new("keylock", id, "Db.dbo.Stamp", "PK_Stamp",
            [new(owner, "X", null)], [new(waiter, "X", "wait")]);
        var graph = new GraphDetails(new(["1"], [Worker("1"), Worker("2")], [Key("a","1","2"), Key("b","2","1")]));
        var cache = new ResolutionCache();
        foreach (var worker in graph.Processes) cache.SelectSource(worker.Process, 0, SqlSource.Paste(sql));
        using var model = new WalkthroughViewModel(new Offline(), graph, CycleList.Build(graph),
            new Dictionary<int, KeyCandidate>(), "server", cache);
        await model.SelectCycleAsync(0);
        await model.CompleteAsync();
        foreach (var pane in new[] { model.Left!, model.Right! })
        {
            Assert.That(pane.HeldCard.Detail, Does.Contain("INSERT").And.Contain("line 3").And.Contain("UPDATE").And.Contain("line 2"));
            Assert.That(pane.HeldCard.Explanation!.Reason, Does.Contain("UPDATE").And.Contain("cannot confirm"));
            Assert.That(pane.RequestedCard.Detail, Does.Contain("INSERT").And.Not.Contain("UPDATE"));
        }
    }

    [TestCase(true)]
    [TestCase(false)]
    public async Task InspectorSelectionIsSharedBeforeFirstWalkthroughStep(bool file)
    {
        const string sql = "CREATE PROC dbo.P AS SELECT 1";
        var source = file ? SqlSource.FromFile("P.sql", sql) : SqlSource.Paste(sql);
        Participant Worker(string id) => new(id, id, null, null, null, [new("Db.dbo.P", "1", "SELECT 1")]);
        var graph = new GraphDetails(new(["142"], [Worker("142"), Worker("94")], [
            new("keylock", "r1", "Db.dbo.Stamp", "IX", [new("142", "X", null)], [new("94", "S", "wait")]),
            new("keylock", "r2", "Db.dbo.Stamp", "IX", [new("94", "X", null)], [new("142", "S", "wait")])]));
        var cache = new ResolutionCache();
        var row = LockRow.Build(graph).Single(r => r.Worker.Process.Spid == "142");
        using (var inspector = new DeadlockAnalyser.ViewModels.Inspection.SqlInspectorViewModel(new Offline(), row, "", 0, cache))
        {
            cache.SelectSource(row.Worker.Process, 0, source);
            await inspector.RefreshAsync(true);
        }
        using var model = new WalkthroughViewModel(new Offline(), graph, CycleList.Build(graph),
            new Dictionary<int, KeyCandidate>(), "", cache);
        await model.SelectCycleAsync(0);
        var peer = new[] { model.Left!, model.Right! }.Single(p => p.Row.Worker.Process.Spid == "94");
        Assert.That(peer.Inspection.Sources[0], Is.SameAs(source));
    }

    private const string Read = "SELECT * FROM dbo.Stamp WHERE Id=5";

    private sealed class Offline : ISqlDependencyReader
    {
        public Task<Dictionary<string, SqlSource>> DependenciesAsync(string server, string database,
            string schema, string name, CancellationToken token, int? expectedId = null, string? captured = null)
            => throw new AssertionException("Unexpected server lookup");
    }

    private static WalkthroughViewModel Create(ResolutionCache? cache = null, bool victim = true,
        bool multiple = false, bool view = false)
    {
        var a = new Participant("a", "51", null, null, "EXEC dbo.Run",
            [new("Db.dbo.Tr", "4", view ? "SELECT * FROM dbo.V" : Read),
             new("Db.dbo.Run", "3", "UPDATE dbo.Fire SET Flag=1")]);
        var b = new Participant("b", "52", null, null, null, [new("Db.dbo.P", "7", Read)]);
        var resources = new List<Resource>
        {
            new("keylock", "r1", "Db.dbo.Stamp", "IX", [new("a", "X", null)], [new("b", "S", "wait")]),
            new("keylock", "r2", "Db.dbo.Stamp", "IX", [new("b", "X", null)], [new("a", "S", "wait")])
        };
        if (multiple) resources.Add(resources[1] with { Id = "r3" });
        var graph = new GraphDetails(new(victim ? ["a"] : [], [a, b], [.. resources]));
        var keys = new Dictionary<int, KeyCandidate> { [1] = new("Id = 4"), [2] = new("Id = 5") };
        if (view)
            cache!.Dependencies(a)["Db.dbo.V"] = SqlSource.Paste("CREATE VIEW dbo.V AS SELECT * FROM dbo.Stamp");
        return new(new Offline(), graph, CycleList.Build(graph), keys, "server", cache ?? new());
    }

    [Test]
    public async Task StepsRevealTheWaitArrowsBeforeTheVictim()
    {
        using var model = Create();
        await model.SelectCycleAsync(0);
        Assert.That(model.CanRestart, Is.False);
        Assert.That(model.Right!.Owner, Is.Null);
        Assert.That(model.Right.HeldCard.Clickable, Is.False);
        for (int i = 0; i < 5; i++)
        {
            if (i > 0) await model.NextAsync();
            Assert.That(model.Progress.Single(p => p.Current).Index, Is.EqualTo(i));
            Assert.That(model.CanRestart, Is.EqualTo(i > 0));
            Assert.That(model.CanShowComplete, Is.EqualTo(i < 4));
            Assert.That(model.ToRight, Is.EqualTo(i >= 2));
            Assert.That(model.ToLeft, Is.EqualTo(i >= 3));
            Assert.That(model.ShowVictim, Is.EqualTo(i == 4));
            Assert.That(model.Left!.IsVictim, Is.EqualTo(i == 4));
            Assert.That(model.Left.State.Contains("VICTIM"), Is.EqualTo(i == 4));
        }
        Assert.That(model.NextLabel, Is.EqualTo("Replay"));
        await model.PreviousAsync();
        Assert.That(model.ShowVictim, Is.False);
        await model.CompleteAsync();
        await model.NextAsync();
        Assert.That(model.Position, Is.Zero);
        Assert.That(model.ToLeft || model.ToRight, Is.False);
    }

    [Test]
    public async Task OutcomeDoesNotInventAVictim()
    {
        using var model = Create(victim: false);
        await model.SelectCycleAsync(0);
        await model.CompleteAsync();
        Assert.That(model.ShowVictim, Is.False);
        Assert.That(model.Heading, Is.EqualTo("Cycle complete"));
    }

    [Test]
    public async Task CardsConnectTheSameResolvedKeyAndPreserveCapturedLine()
    {
        using var model = Create();
        await model.SelectCycleAsync(0);
        await model.CompleteAsync();
        Assert.That(model.Left!.HeldCard.Mode, Is.EqualTo("X"));
        Assert.That(model.Left.HeldCard.Title, Is.EqualTo("Held · R1 Key Lock (Id = 4)"));
        Assert.That(model.Right!.RequestedCard.Mode, Is.EqualTo("S"));
        Assert.That(model.Right.RequestedCard.Title, Is.EqualTo("Requested · R1 Key Lock (Id = 4)"));
        Assert.That(model.Right.RequestedCard.Clickable, Is.True);
        Assert.That(model.Right.RequestedCard.Detail, Does.Contain("SELECT · line 7"));
    }

    [Test]
    public async Task TriggerWaitAndCallerAcquisitionShowSeparateFrames()
    {
        var cache = new ResolutionCache();
        cache.Remember("server", "Db", "dbo", "Tr",
            $"CREATE TRIGGER dbo.Tr ON dbo.Fire AFTER UPDATE AS\nBEGIN\nSET NOCOUNT ON;\n{Read};\nEND");
        cache.Remember("server", "Db", "dbo", "Run",
            "CREATE PROC dbo.Run AS\nUPDATE dbo.Stamp SET Id=4;\nUPDATE dbo.Fire SET Flag=1;");
        using var model = Create(cache);
        await model.SelectCycleAsync(0);
        Assert.That(model.Left!.SelectedIndex, Is.EqualTo(1));
        Assert.That(model.Left.CanToggle, Is.False);
        await model.CompleteAsync();
        var pane = model.Left!;
        Assert.That(pane.SeparateFrames, Is.True);
        var statements = pane.Statements();
        Assert.That(statements[0].Badge, Does.Contain("FRAME 2"));
        Assert.That(statements[0].View.Sql.FirstLine, Is.EqualTo(2));
        Assert.That(statements[1].Badge, Does.Contain("TRIGGER"));
        Assert.That(statements[1].View.Sql.FirstLine, Is.EqualTo(4));
        pane.SelectFrame(1);
        Assert.That(pane.Statements(), Has.Length.EqualTo(1));
    }

    [Test]
    public async Task ManualViewShowsUnderlyingTableOnlyWhenWaiting()
    {
        var cache = new ResolutionCache();
        using var model = Create(cache, view: true);
        await model.SelectCycleAsync(0);
        Assert.That(model.Left!.Dependencies, Is.Empty);
        await model.CompleteAsync();
        Assert.That(model.Left!.ToggleLabel, Is.EqualTo("Show dependency"));
        var dependency = model.Left.DependencyAt(0);
        Assert.That(dependency.View.Sql.Text, Does.Contain("dbo.Stamp"));
        Assert.That(dependency.Pending, Is.True);
    }

    [TestCase("Db.dbo.Run", "CREATE PROC dbo.Run AS SELECT 1", true)]
    [TestCase("Other.dbo.Run", "CREATE PROC dbo.Run AS SELECT 1", false)]
    [TestCase("Db.other.Run", "CREATE PROC dbo.Run AS SELECT 1", false)]
    [TestCase("Db.dbo.Run", "CREATE PROC dbo.Other AS SELECT 1", false)]
    [TestCase("Db.dbo.Run", "SELECT 1", false)]
    public async Task SharesOnlyMatchingProcedureDefinitionsAcrossFramePositions(string caller, string sql, bool share)
    {
        var cache = new ResolutionCache();
        var a = new Participant("a", "51", null, null, null, [new("Db.dbo.Run", "1", "SELECT 1")]);
        var b = new Participant("b", "52", null, null, null,
            [new("Db.dbo.Child", "1", Read), new(caller, "1", "SELECT 1")]);
        var graph = new GraphDetails(new(["a"], [a,b], [
            new("keylock", "r1", "Db.dbo.Stamp", "IX", [new("a", "X", null)], [new("b", "S", "wait")]),
            new("keylock", "r2", "Db.dbo.Stamp", "IX", [new("b", "X", null)], [new("a", "S", "wait")])]));
        using var model = new WalkthroughViewModel(new Offline(), graph, CycleList.Build(graph),
            new Dictionary<int, KeyCandidate>(), "", cache);
        await model.SelectCycleAsync(0);
        var source = SqlSource.Paste(sql);
        cache.SelectSource(a, 0, source);
        await model.RefreshSourceAsync(model.Left!);
        Assert.That(model.Right!.Inspection.Sources[1], Is.EqualTo(share ? source : SqlSource.Captured));
        Assert.That(model.Right.Inspection.Sources[0], Is.EqualTo(SqlSource.Captured));
        if (!share) return;
        cache.SelectSource(a, 0, SqlSource.Captured);
        await model.RefreshSourceAsync(model.Left!);
        Assert.That(model.Right!.Inspection.Sources[1], Is.EqualTo(SqlSource.Captured));
        cache.SelectSource(b, 1, SqlSource.Captured);
        cache.SelectSource(a, 0, SqlSource.FromFile("run.sql", sql));
        await model.RefreshSourceAsync(model.Left!);
        Assert.That(cache.SelectedSource(b, 1), Is.EqualTo(SqlSource.Captured));
    }

    [Test]
    public async Task SourceRefreshKeepsPositionAndBothFrameSelections()
    {
        var cache = new ResolutionCache();
        using var model = Create(cache);
        await model.SelectCycleAsync(0);
        await model.CompleteAsync();
        var left = model.Left!;
        var right = model.Right!;
        left.SelectFrame(2);
        right.SelectFrame(1);
        cache.SelectSource(left.Row.Worker.Process, 2, SqlSource.Paste("SELECT 42"));
        await model.RefreshSourceAsync(left);
        Assert.That(model.SourceChanged, Is.True);
        Assert.That(model.Position, Is.EqualTo(4));
        Assert.That(model.Left!.SelectedIndex, Is.EqualTo(2));
        Assert.That(model.Left.Inspection.Sources[2].Definition, Is.EqualTo("SELECT 42"));
        Assert.That(model.Right!.SelectedIndex, Is.EqualTo(1));
        Assert.That(model.Right.Inspection, Is.SameAs(right.Inspection));
    }

    [Test]
    public async Task ChangingCycleStartsAgainWithTheNewResources()
    {
        using var model = Create(multiple: true);
        await model.SelectCycleAsync(0);
        await model.CompleteAsync();
        int previous = model.Left!.Wait!.Number;
        await model.SelectCycleAsync(1);
        Assert.That(model.Position, Is.Zero);
        Assert.That(model.ShowVictim, Is.False);
        await model.CompleteAsync();
        Assert.That(model.Left!.Wait!.Number, Is.Not.EqualTo(previous));
    }
}
