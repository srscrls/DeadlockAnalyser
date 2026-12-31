using DeadlockAnalyser.Core.Caching;
using DeadlockAnalyser.Core.Models;
using DeadlockAnalyser.Core.Overview;
using DeadlockAnalyser.Core.Resources.Keys;
using DeadlockAnalyser.Core.Sources;
using NUnit.Framework;

namespace DeadlockAnalyser.Tests.Caching;

public class ResolutionCacheTests
{
    [Test]
    public void SharingStaysWithinReportAndPreservesExplicitChoices()
    {
        Participant Worker(string id) => new(id, id, null, null, null, [new("Db.dbo.P", "1", "SELECT 1")]);
        var a = Worker("1");
        var b = Worker("2");
        var c = Worker("3");
        var other = a with { };
        var cache = new ResolutionCache();
        var graph = new GraphDetails(new([], [a, b, c], []));
        var source = SqlSource.FromFile("P.sql", "CREATE PROC dbo.P AS SELECT 1");
        cache.SelectSource(a, 0, source);
        cache.ShareProcedures(new GraphDetails(new([], [other], [])));
        Assert.That(cache.SelectedSource(other, 0), Is.Null);
        cache.ShareProcedures(graph);
        cache.SelectSource(b, 0, SqlSource.Captured);
        cache.ShareProcedures(graph);
        Assert.That(cache.SelectedSource(c, 0), Is.SameAs(source));
        cache.SelectSource(a, 0, SqlSource.Paste("CREATE PROC dbo.P AS SELECT 2"));
        cache.ShareProcedures(graph);
        Assert.That(cache.SelectedSource(b, 0), Is.SameAs(SqlSource.Captured));
        Assert.That(cache.SelectedSource(c, 0)!.Definition, Does.EndWith("SELECT 2"));
    }

    [Test]
    public void OverridesFollowTheParticipantAndFrameAcrossViews()
    {
        var first = new Participant("p", "51", null, null, null, [new("dbo.P", "1", "SELECT 1")]);
        var other = first with { };
        var graph = new DeadlockGraph([], [first], []);
        var cache = new ResolutionCache();
        var source = SqlSource.FromFile("sample.sql", "SELECT 1");
        cache.SelectSource(first, 0, source);
        var worker = new GraphDetails(graph).Processes.Single();
        Assert.That(cache.SelectedSource(worker.Process, 0), Is.EqualTo(source));
        Assert.That(cache.SelectedSource(other, 0), Is.Null);
        Assert.That(cache.SelectedSource(first, 1), Is.Null);
        Assert.That(new ResolutionCache().SelectedSource(first, 0), Is.Null);
    }

    [Test]
    public void RefreshPreservesManualSourcesAndExplicitResets()
    {
        var worker = new Participant("p", "51", null, null, null, []);
        var graph = new DeadlockGraph([], [worker], []);
        var cache = new ResolutionCache();
        var paste = SqlSource.Paste("SELECT 2");
        cache.SelectSource(worker, 0, paste);
        cache.SelectSource(worker, 1, SqlSource.Captured);
        cache.Invalidate(graph, "local", [("db", "dbo", "P")]);
        cache.Remember("local", "db", "dbo", "P", "SELECT 3");
        Assert.That(cache.SelectedSource(worker, 0), Is.SameAs(paste));
        Assert.That(cache.SelectedSource(worker, 1), Is.SameAs(SqlSource.Captured));
        Assert.That(cache.SelectedSource(worker, 1)!.Definition, Is.Null);
    }

    [Test]
    public void ResourceNumbersAreLocalToEachCaptureAndServer()
    {
        var first = new DeadlockGraph([], [], []);
        var second = first with { };
        var cache = new ResolutionCache();
        cache.RememberKey(first, "local", 1, new KeyCandidate("Id=4"));
        cache.RememberKey(second, "local", 1, new KeyCandidate("Id=5"));
        Assert.That(cache.Keys(first, "local")[1], Is.EqualTo(new KeyCandidate("Id=4")));
        Assert.That(cache.Keys(second, "local")[1], Is.EqualTo(new KeyCandidate("Id=5")));
        Assert.That(cache.Keys(first, "other"), Is.Empty);
        Assert.That(new ResolutionCache().Keys(first, "local"), Is.Empty);
    }

    [Test]
    public void RefreshOnlyInvalidatesSelectedKeysAndNamedProceduresOnTheChosenServer()
    {
        var selected = new DeadlockGraph([], [], []);
        var other = selected with { };
        var cache = new ResolutionCache();
        cache.RememberKey(selected, "A", 1, new KeyCandidate("Id=4"));
        cache.RememberKey(selected, "B", 1, new KeyCandidate("Id=5"));
        cache.RememberKey(other, "A", 1, new KeyCandidate("Id=6"));
        cache.Remember("A", "db", "dbo", "P", "old");
        cache.Remember("B", "db", "dbo", "P", "other server");
        cache.Remember("A", "db", "dbo", "Q", "other procedure");

        cache.Invalidate(selected, "A", [("db", "dbo", "P")]);

        Assert.That(cache.Keys(selected, "A"), Is.Empty);
        Assert.That(cache.Keys(selected, "B")[1], Is.EqualTo(new KeyCandidate("Id=5")));
        Assert.That(cache.Keys(other, "A")[1], Is.EqualTo(new KeyCandidate("Id=6")));
        Assert.That(cache.Definition("A", "db", "dbo", "P"), Is.Null);
        Assert.That(cache.Definition("B", "db", "dbo", "P"), Is.EqualTo("other server"));
        Assert.That(cache.Definition("A", "db", "dbo", "Q"), Is.EqualTo("other procedure"));
    }

    [Test]
    public void DefinitionsRequireTheSameServerDatabaseSchemaAndName()
    {
        var cache = new ResolutionCache();
        cache.Remember("server", "db", "dbo", "P", "SELECT 1");
        Assert.That(cache.Definition("other", "db", "dbo", "P"), Is.Null);
        Assert.That(cache.Definition("server", "other", "dbo", "P"), Is.Null);
        Assert.That(cache.Definition("server", "db", "other", "P"), Is.Null);
        Assert.That(cache.Definition("server", "db", "dbo", "p"), Is.Null);
        Assert.That(cache.Definition("server", "db", "dbo", "P"), Is.EqualTo("SELECT 1"));
        cache.Remember("server", "db", "dbo", "P", "SELECT 2");
        Assert.That(cache.Definition("server", "db", "dbo", "P"), Is.EqualTo("SELECT 2"));
        Assert.That(new ResolutionCache().Definition("server", "db", "dbo", "P"), Is.Null);
    }
}
