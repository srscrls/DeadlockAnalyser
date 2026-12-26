using DeadlockAnalyser.Core.Caching;
using DeadlockAnalyser.Core.Models;
using DeadlockAnalyser.Core.Resources.Keys;
using DeadlockAnalyser.Core.Resources;
using NUnit.Framework;

namespace DeadlockAnalyser.Tests.Resources;

public class DatabaseMappingTests
{
    private static readonly DatabaseMapping Mapping = new("Source", 6, "local", "Copy", 8);
    private static readonly Resource Key = new("keylock", "key", "Source.dbo.Orders", "CX", [],
        [new("a", "X", "wait")])
    {
        Attributes = new Dictionary<string,string> { ["dbid"] = "6", ["hobtid"] = "100" }
    };
    private static readonly DeadlockGraph Graph = new([], [new Participant("a", "1", null, null, null, [])
    {
        Attributes = new Dictionary<string,string> { ["waitresource"] = "KEY: 6:100 (111111111111)" }
    }], [Key]);

    [Test]
    public void RestoreValidationRequiresOneIdentifiableDatabase()
    {
        var key = ResourceLocator.From(Graph, Key);
        Assert.That(DatabaseMapping.CanMap([key]), Is.True);
        Assert.That(DatabaseMapping.CanMap([]), Is.False);
        Assert.That(DatabaseMapping.CanMap([key with { HobtId = null }]), Is.False);
        Assert.That(DatabaseMapping.CanMap([key, key with { DatabaseId = 7 }]), Is.False);
        Assert.That(DatabaseMapping.CanMap([key, key with { Database = "Elsewhere" }]), Is.False);
    }

    [Test]
    public void OriginalEvidenceIsPreservedWhenDestinationChanges()
    {
        var source = ResourceLocator.From(Graph, Key);
        var copy = Mapping.Resolve(source, "local");
        Assert.That(copy.CheckTarget("Copy", 8), Is.Null);
        Assert.That(source.CheckTarget("Copy", 8), Is.Not.Null);
        Assert.That(copy.CheckTarget("Copy", 9), Is.Not.Null);
        Assert.That(copy.HobtId, Is.EqualTo(source.HobtId));
        Assert.That(KeyLock.Hash(Graph, source), Is.EqualTo("111111111111"));
        Assert.That(KeyLock.Hash(Graph, copy), Is.Null);
    }

    [TestCase("Other", 6, "local", 100)]
    [TestCase("Source", 7, "local", 100)]
    [TestCase("Source", 6, "other", 100)]
    [TestCase("Source", 6, "local", null)]
    public void RejectsUnrelatedResources(string db, int id, string server, long? hobt)
    {
        var locator = ResourceLocator.From(Graph, Key) with { Database = db, DatabaseId = id, HobtId = hobt };
        Assert.Throws<InvalidOperationException>(() => Mapping.Resolve(locator, server));
    }

    [Test]
    public void ProcedureMappingIsScopedToItsOwnCache()
    {
        var original = new ResolutionCache();
        var restore = new ResolutionCache { Mapping = Mapping };
        restore.Remember("local", "Source", "dbo", "ReadOrder", "SELECT 1");
        Assert.That(restore.DatabaseFor("Source"), Is.EqualTo("Copy"));
        Assert.That(original.DatabaseFor("Source"), Is.EqualTo("Source"));
        Assert.That(original.Definition("local", "Source", "dbo", "ReadOrder"), Is.Null);
        Assert.Throws<InvalidOperationException>(() => restore.DatabaseFor("Other"));
    }
}
