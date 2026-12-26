using DeadlockAnalyser.Core.Comparison;
using DeadlockAnalyser.Core.Models;
using NUnit.Framework;

namespace DeadlockAnalyser.Tests.Comparison;

public class ComparisonTests
{
    private static DeadlockGraph Example(string id, string mode = "S")
    {
        var p = new Participant(id, "10", null, null, null,
            [new("dbo.P", "3", "select 1"), new("dbo.P", "5", "select 2")]);
        var r = new Resource("keylock", "key" + id, "dbo.T", "PK_T",
            [new("owner", "X", null)], [new(id, mode, "wait")]);
        return new([id], [p], [r]);
    }

    [Test]
    public void DuplicateSourcesAreKeptWithoutCreatingRecurrence()
    {
        var batch = ComparisonBatch.Build([("original", Example("a")), ("copy", Example("a"))]);
        Assert.That(batch.Imported, Is.EqualTo(2));
        Assert.That(batch.Graphs.Single().Sources, Is.EqualTo(new[] { "original", "copy" }));
        Assert.That(batch.Groups, Has.Length.EqualTo(1));
    }

    [Test]
    public void RepeatedFramesCountOnceAndChangingIdsPreservesProfile()
    {
        var batch = ComparisonBatch.Build([("a", Example("a")), ("b", Example("b"))]);
        foreach (var category in new[] { "Resource profile", "Procedure", "Victim stack", "Index" })
            Assert.That(batch.Groups.Single(g => g.Category == category).Count, Is.EqualTo(2));
    }

    [Test]
    public void DifferentRequestsShareObjectButNotProfile()
    {
        var batch = ComparisonBatch.Build([("a", Example("a")), ("b", Example("b", "U"))]);
        Assert.That(batch.Groups.Any(g => g.Category == "Resource profile"), Is.False);
        var fields = ComparisonBatch.Compare(batch.Graphs[0], batch.Graphs[1]).ToDictionary(f => f.Field);
        Assert.That(fields["Object"].Result, Is.EqualTo("Same"));
        Assert.That(fields["Request → owner"].Result, Is.EqualTo("Different"));
    }
}
