using DeadlockAnalyser.Core;
using NUnit.Framework;

namespace DeadlockAnalyser.Tests;

public class ResolutionCacheTests
{
    [Test]
    public void ResourceNumbersAreLocalToEachCaptureAndServer()
    {
        var first = new DeadlockGraph([], [], []);
        var second = first with { };
        var cache = new ResolutionCache();
        cache.RememberKey(first, "local", 1, "Id=4");
        cache.RememberKey(second, "local", 1, "Id=5");
        Assert.That(cache.Keys(first, "local")[1], Is.EqualTo("Id=4"));
        Assert.That(cache.Keys(second, "local")[1], Is.EqualTo("Id=5"));
        Assert.That(cache.Keys(first, "other"), Is.Empty);
        Assert.That(new ResolutionCache().Keys(first, "local"), Is.Empty);
    }

    [Test]
    public void RefreshOnlyInvalidatesSelectedKeysAndNamedProceduresOnTheChosenServer()
    {
        var selected = new DeadlockGraph([], [], []);
        var other = selected with { };
        var cache = new ResolutionCache();
        cache.RememberKey(selected, "A", 1, "Id=4");
        cache.RememberKey(selected, "B", 1, "Id=5");
        cache.RememberKey(other, "A", 1, "Id=6");
        cache.Remember("A", "db", "dbo", "P", "old");
        cache.Remember("B", "db", "dbo", "P", "other server");
        cache.Remember("A", "db", "dbo", "Q", "other procedure");

        cache.Invalidate(selected, "A", [("db", "dbo", "P")]);

        Assert.That(cache.Keys(selected, "A"), Is.Empty);
        Assert.That(cache.Keys(selected, "B")[1], Is.EqualTo("Id=5"));
        Assert.That(cache.Keys(other, "A")[1], Is.EqualTo("Id=6"));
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
