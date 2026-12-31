using DeadlockAnalyser.Core.Comparison;
using DeadlockAnalyser.Core.Cycles;
using DeadlockAnalyser.Core.Interfaces;
using DeadlockAnalyser.Core.Models;
using DeadlockAnalyser.Core.Overview;
using DeadlockAnalyser.Core.Resources.Keys;
using DeadlockAnalyser.ViewModels.Analysis;
using DeadlockAnalyser.ViewModels.Comparison;
using DeadlockAnalyser.ViewModels.Overview;
using DeadlockAnalyser.ViewModels.Processes;
using DeadlockAnalyser.ViewModels.Resources;
using DeadlockAnalyser.ViewModels.Shell;
using NUnit.Framework;

namespace DeadlockAnalyser.Tests.ViewModels;

public class ViewModelTests
{
    [Test]
    public async Task ClipboardImportKeepsPreviousGraphOnInvalidXml()
    {
        var reader = new DeadlockAnalyser.Infrastructure.Xml.DeadlockXmlReader();
        var shell = new ShellViewModel(new DeadlockAnalyser.Infrastructure.FileSystem.DeadlockFileReader(reader), reader);
        const string xml = """
            <?xml version="1.0" encoding="utf-16"?>
            <deadlock>
              <victim-list><victimProcess id="p1"/></victim-list>
              <process-list><process id="p1"/><process id="p2"/></process-list>
              <resource-list><keylock/></resource-list>
            </deadlock>
            """;
        await shell.ImportXmlAsync(xml, default);
        var row = shell.Rows.Single();
        Assert.That(row.Source, Does.Contain("Clipboard"));
        Assert.ThrowsAsync<System.Xml.XmlException>(() => shell.ImportXmlAsync("<bad", default));
        Assert.That(shell.Selected, Is.SameAs(row));
    }

    private static DeadlockGraph Example(string victim = "b") => new([victim],
        [new("a", "51", null, null, null, []), new("b", "52", null, null, null, [])],
        [new("keylock", "1", "dbo.A", "PK_A", [new("a", "X", null)], [new("b", "S", "wait")]),
         new("keylock", "2", "dbo.B", "PK_B", [new("b", "X", null)], [new("a", "S", "wait")])]);

    private sealed class Files(DeadlockImportResult result) : IDeadlockFileReader
    {
        public Task<DeadlockImportResult> ReadAsync(string[] paths, CancellationToken token) =>
            Task.FromResult(result);
    }

    [Test]
    public async Task FileImportResetsEventOptionsAndPreservesDuplicateNotes()
    {
        var graph = Example();
        var result = new DeadlockImportResult(ComparisonBatch.Build([("one", graph), ("two", graph)]), ["first", "second"]);
        var shell = new ShellViewModel(new Files(result), new DeadlockAnalyser.Infrastructure.Xml.DeadlockXmlReader());
        shell.Load(result, "other", true);
        await shell.ImportFilesAsync(["one", "two"], CancellationToken.None);
        Assert.That(shell.AutoResolve, Is.False);
        Assert.That(shell.Server, Is.EqualTo("lpc:localhost"));
        Assert.That(shell.Selected, Is.SameAs(shell.Rows.Single()));
        Assert.That(shell.Status, Does.Contain("1 duplicates"));
        Assert.That(shell.Notes, Is.EqualTo("first\nsecond"));
        Assert.That(shell.Cycles.Paths, Has.Count.EqualTo(1));
        shell.Select(null);
        Assert.That(shell.Details, Is.Null);
        Assert.That(shell.Cycles.Paths, Is.Empty);
    }

    [Test]
    public void CancelledImportLeavesActiveSelectionIntact()
    {
        var result = new DeadlockImportResult(ComparisonBatch.Build([("one", Example())]), []);
        var shell = new ShellViewModel(new Files(result), new DeadlockAnalyser.Infrastructure.Xml.DeadlockXmlReader());
        shell.Load(result, "other", true);
        var before = shell.Selected;
        Assert.ThrowsAsync<OperationCanceledException>(() => shell.ImportFilesAsync(["two"], new(true)));
        Assert.That(shell.Selected, Is.SameAs(before));
        Assert.That(shell.AutoResolve, Is.True);
    }

    [Test]
    public void ProcessesStartOnVictimAndHideUnusedEcid()
    {
        var model = new ProcessesViewModel(new(Example()));
        Assert.That(model.InitialWorker?.Process.Id, Is.EqualTo("b"));
        Assert.That(model.ShowEcid, Is.False);
        Assert.That(new ProcessesViewModel(null).InitialWorker, Is.Null);
    }

    [Test]
    public void ChangingResourceReplacesRequestsAndClearsUnmappedKeys()
    {
        var model = new ResourcesViewModel(new(Example()));
        model.Select(model.Rows[0]);
        Assert.That(model.Requests.First().Participant?.Process.Id, Is.EqualTo("a"));
        Assert.That(model.ShowRequestType, Is.True);
        model.UpdateKeys(new Dictionary<int, KeyCandidate> { [1] = new("Id = 42") });
        Assert.That(model.Rows[0].KeyValue, Is.EqualTo("Id = 42"));
        model.Select(model.Rows[1]);
        Assert.That(model.Requests.First().Participant?.Process.Id, Is.EqualTo("b"));
        model.UpdateKeys(new Dictionary<int, KeyCandidate>());
        Assert.That(model.Rows[0].KeyValue, Is.Null);
        model.Select(null);
        Assert.That(model.Requests, Is.Empty);
    }

    [Test]
    public void OverviewAndAnalysisUseTheSameCycleAndRefreshCurrentKeys()
    {
        var details = new GraphDetails(Example());
        var paths = CycleList.Build(details);
        var overview = new OverviewViewModel(details, paths);
        var analysis = new AnalysisViewModel(paths);
        var keys = new Dictionary<int, KeyCandidate> { [1] = new("Id = 42") };
        overview.Select(overview.InitialIndex, keys);
        analysis.UpdateKeys(keys);
        Assert.That(overview.InitialIndex, Is.EqualTo(1));
        Assert.That(overview.UseModal, Is.True);
        Assert.That(overview.Steps, Has.Length.EqualTo(4));
        Assert.That(analysis.ReportFor(0)!.Workers.Any(w => w.Held.Contains("Id = 42")), Is.True);
        overview.Select(1, new Dictionary<int, KeyCandidate>());
        Assert.That(overview.Rows.SelectMany(r => r.Held).All(e => e.KeyValue == null), Is.True);
        Assert.That(new OverviewViewModel(details, paths with { Truncated = true }).InitialIndex, Is.Zero);
    }

    [Test]
    public void ComparisonClearsDifferencesWhenSecondSelectionIsRemoved()
    {
        var batch = ComparisonBatch.Build([("one", Example()), ("two", Example("a"))]);
        var model = new ComparisonViewModel(batch.Groups[0]);
        model.Compare(model.InitialLeft, model.InitialRight);
        Assert.That(model.Differences, Is.Not.Empty);
        model.Compare(model.InitialLeft, null);
        Assert.That(model.Differences, Is.Empty);
        Assert.That(model.Hint, Does.Contain("two distinct"));
    }
}
