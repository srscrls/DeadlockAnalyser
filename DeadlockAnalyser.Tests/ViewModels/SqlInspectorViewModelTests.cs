using DeadlockAnalyser.Core.Interfaces;
using DeadlockAnalyser.Core.Models;
using DeadlockAnalyser.Core.Overview;
using DeadlockAnalyser.Core.Resources.Keys;
using DeadlockAnalyser.Core.Sources;
using DeadlockAnalyser.ViewModels.Inspection;
using NUnit.Framework;

namespace DeadlockAnalyser.Tests.ViewModels;

public class SqlInspectorViewModelTests
{
    private const string Read = "SELECT * FROM dbo.Stamp WHERE Id=5";

    private sealed class Offline : ISqlDependencyReader
    {
        public Task<Dictionary<string, SqlSource>> DependenciesAsync(string server, string database,
            string schema, string name, CancellationToken token, int? expectedId = null, string? captured = null)
            => throw new AssertionException("Unexpected dependency lookup");
    }

    private static SqlInspectorViewModel Create(int index = 0, bool exchange = false)
    {
        var worker = new Participant("a", "51", null, null, "EXEC dbo.Run",
            [new("Db.dbo.Tr", "4", Read), new("Db.dbo.Run", "3", "UPDATE dbo.Fire SET Flag=1")])
            { Attributes = new Dictionary<string, string> { ["trancount"] = "1" } };
        var held = new Resource("keylock", "key1", "Db.dbo.Stamp", "IX",
            [new("a", "X", null)], [new("b", "S", "wait")]);
        var requested = exchange
            ? new Resource("exchangeEvent", "pipe", null, null, [new("b", null, null)], [new("a", null, null)])
                { Attributes = new Dictionary<string, string> { ["nodeId"] = "9", ["WaitType"] = "e_waitPipeGetRow" } }
            : new Resource("keylock", "key2", "Db.dbo.Stamp", "CX",
                [new("b", "X", null)], [new("a", "S", "wait")]);
        var graph = new GraphDetails(new(["a"], [worker, new("b", "52", null, null, null, [])], [held, requested]));
        var row = LockRow.Build(graph, keyValues: new Dictionary<int, KeyCandidate> { [2] = new("Id = 5") })[0];
        return new(new Offline(), row, "server", index);
    }

    [TestCase(1, 1)]
    [TestCase(-1, 0)]
    [TestCase(10, 0)]
    public void ExpansionPreservesSelection(int initial, int expected)
    {
        using var model = Create(initial);
        Assert.That(model.SelectedIndex, Is.EqualTo(expected));
        Assert.That(model.Frames.Single(f => f.IsExpanded).Index, Is.EqualTo(expected));
        model.ExpandAll(true);
        Assert.That(model.Frames.All(f => f.IsExpanded), Is.True);
        model.ExpandAll(false);
        Assert.That(model.Frames.Any(f => f.IsExpanded), Is.False);
        Assert.That(model.Frames.Single(f => f.IsSelected).Index, Is.EqualTo(expected));
        model.Select(2);
        Assert.That(model.Selected.Label, Does.Contain("Input buffer"));
        Assert.That(model.Selected.IsExpanded, Is.True);
    }

    [Test]
    public async Task DistinguishesIndexesAndReportsBlockingModesAndCurrentKey()
    {
        using var model = Create();
        await model.RefreshAsync();
        Assert.That(model.Reasons[0].Summary, Does.Contain("Stamp · IX"));
        var request = model.Reasons[1];
        Assert.That(request.Summary, Does.Contain("SELECT · Frame 1, line 4").And.Contain("Stamp · CX"));
        Assert.That(request.Details.Modes.Select(m => m.Key), Is.EqualTo(new[] { "S", "IS" }));
        Assert.That(request.Details.Fields.ToDictionary()["Current key"], Is.EqualTo("Id = 5"));
        Assert.That(request.Details.Fields.ToDictionary()["Transaction"], Does.Contain("count 1"));
        var peer = request.Details.Conflicts.Single();
        Assert.That(peer.Summary, Is.EqualTo("SPID 51 is blocked by SPID 52"));
        Assert.That(peer.HeldMode, Is.EqualTo("X · Exclusive"));
        Assert.That(peer.RequestedMode, Is.EqualTo("S · Shared"));
        Assert.That(model.Frames.Last().Sql!.Start, Is.EqualTo(-1));
    }

    [Test]
    public async Task ManualDefinitionRefreshesLineNumbersAndRetainsSelectedFrame()
    {
        using var model = Create(1);
        await model.RefreshAsync();
        var previous = model.Reasons[1];
        model.Cache.SelectSource(model.Row.Worker.Process, 0, new("Paste", "CREATE PROC dbo.Tr AS\n" + Read, ""));
        model.ExpandAll(false);
        await model.RefreshAsync(sourceChanged: true);
        Assert.That(model.SelectedIndex, Is.EqualTo(1));
        Assert.That(model.Selected.IsExpanded, Is.True);
        Assert.That(model.SourceChanged && model.CanLoadSource, Is.True);
        Assert.That(model.Frames[0].ShowNumbers, Is.True);
        Assert.That(model.Reasons[1].Summary, Does.Contain("Frame 1, line 2"));
        Assert.That(model.Reasons[1].Details, Is.Not.SameAs(previous.Details));
    }

    [Test]
    public async Task ExchangeDetailsOmitLockModesAndTable()
    {
        using var model = Create(exchange: true);
        await model.RefreshAsync();
        var reason = model.Reasons.Single(r => r.Entry.Exchange);
        Assert.That(reason.Summary, Is.EqualTo("Parallel exchange"));
        Assert.That(reason.Details.Modes, Is.Empty);
        Assert.That(reason.Details.Fields.ToDictionary()["Node"], Is.EqualTo("9"));
        Assert.That(reason.Details.Fields.ToDictionary()["Wait type"], Is.EqualTo("e_waitPipeGetRow"));
        Assert.That(reason.Details.Fields.ToDictionary().ContainsKey("Table"), Is.False);
    }

    [Test]
    public async Task TriggerAndCallerDisplaySeparateAcquisitionAndWait()
    {
        using var model = Create();
        model.Cache.Remember("server", "Db", "dbo", "Tr",
            $"CREATE TRIGGER dbo.Tr ON dbo.Fire AFTER UPDATE AS\nBEGIN\nSET NOCOUNT ON;\n{Read};\nEND");
        model.Cache.Remember("server", "Db", "dbo", "Run",
            "CREATE PROC dbo.Run AS\nUPDATE dbo.Stamp SET Id=4;\nUPDATE dbo.Fire SET Flag=1;");
        await model.RefreshAsync();
        Assert.That(model.Frames[0].Header, Does.Contain("Executing").And.Contain("Transaction scope"));
        Assert.That(model.Frames[1].Header, Does.Contain("Likely acquisition"));
        Assert.That(model.Reasons[0].Summary, Does.Contain("UPDATE · Frame 2, line 2"));
        Assert.That(model.Frames[0].Requests.Single(), Is.SameAs(model.Row.Requested[0]));
    }
}
