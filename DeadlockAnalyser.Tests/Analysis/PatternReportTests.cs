using DeadlockAnalyser.Core.Analysis;
using static DeadlockAnalyser.Tests.Analysis.AnalysisFixture;
using DeadlockAnalyser.Core.Resources.Keys;
using NUnit.Framework;

namespace DeadlockAnalyser.Tests.Analysis;

public class PatternReportTests
{
    [TestCase("keylock", "CX", "Bookmark lookup")]
    [TestCase("keylock", "IX", "Opposite key")]
    [TestCase("ridlock", null, "Heap RID")]
    [TestCase("pagelock", null, "Page lock")]
    [TestCase("exchangeEvent", null, "Parallel exchange")]
    public void IdentifiesSelectedCycle(string type, string? index, string title)
    {
        var report = PatternReport.Build(Cycle(type,index), new Dictionary<int,KeyCandidate>());
        Assert.That(report.Title, Does.StartWith(title));
        Assert.That(report.Victim, Does.Contain("41"));
        Assert.That(report.Advice.Single(a => a.Expanded), Is.SameAs(report.Advice.First()));
        Assert.That(report.Advice.Any(a => a.Code?.Contains("CREATE") == true), Is.False);
    }

    [Test]
    public void ConversionCanCoexistWithOppositeKeys()
    {
        var report = PatternReport.Build(Cycle(index:"IX", request:"convert"), new Dictionary<int,KeyCandidate>());
        Assert.That(report.Title, Does.Contain("Opposite"));
        Assert.That(report.Summary, Does.Contain("conversion"));
    }

    [Test]
    public void PageConversionRetainsPageAdvice()
    {
        var path = Cycle("pagelock", null);
        var wait = path[0].Waiter;
        path[0] = path[0] with { Waiter = wait with { Request = wait.Request with { RequestType = "convert" } } };
        var result = PatternReport.Build(path, new Dictionary<int, KeyCandidate>());
        Assert.That(result.Title, Is.EqualTo("Page lock conversion deadlock"));
        Assert.That(result.Advice[0].Title, Does.Contain("page"));
    }

    private const string Metadata = """
        <columns><column name="Id" covered="1" ordinal="1" descending="1"/>
        <column name="Existing" covered="1" included="1"/>
        <column name="Amount" eligible="1"/></columns>
        """;

    [Test]
    public void UsesCatalogKeyOrderAndRetainsIncludes()
    {
        var report = PatternReport.Build(Cycle(), new Dictionary<int,KeyCandidate> { [2]=new("Id = 4",IndexColumns:Metadata) });
        Assert.That(report.Advice[0].Code, Is.EqualTo("CREATE NONCLUSTERED INDEX [IX]\nON [dbo].[T] ([Id] DESC)\nINCLUDE ([Existing], [Amount]);"));
        Assert.That(report.Advice[1].Title, Does.Contain("REPEATABLEREAD"));
    }

    [TestCase("SELECT * FROM dbo.T")]
    [TestCase("SELECT Id FROM dbo.T")]
    [TestCase("SELECT Amount FROM dbo.Other")]
    [TestCase("SELECT UnknownColumn FROM dbo.T")]
    [TestCase("SELECT Amount FROM dbo.T JOIN dbo.U ON T.Id=U.Id")]
    [TestCase("SELECT Amount FROM dbo.T; DELETE FROM dbo.T")]
    public void SkipsUnsupportedOrCoveredProjection(string sql)
    {
        Assert.That(CoveringIndex.Suggest(sql,Cycle()[1].Resource,new("key",IndexColumns:Metadata)), Is.Null);
    }
}
