using DeadlockAnalyser.Core.Resources.Keys;
using NUnit.Framework;

namespace DeadlockAnalyser.Tests.Resources.Keys;

public class IndexFilterTests
{
    [TestCase("([IsActive]=(1))")]
    [TestCase("([ClosedAt] IS NULL AND [OwnerId] IS NOT NULL)")]
    [TestCase("([Code] IN (N'O''Brien',N'Active'))")]
    [TestCase("([Amount]>=(-2.5) AND [Amount]<(100))")]
    [TestCase("([Some]]Column]<>(0))")]
    public void AcceptsCatalogFilters(string sql)
    {
        var predicate = IndexFilter.Predicate(sql);
        Assert.That(predicate, Is.Not.Null.And.Not.Empty);
        Assert.That(IndexFilter.Predicate(predicate), Is.EqualTo(predicate));
    }

    [TestCase(null)]
    [TestCase("")]
    [TestCase("([Flag]=1); SELECT 2")]
    [TestCase("([Flag]=(1)) -- trailing")]
    [TestCase("([Flag]=@value)")]
    [TestCase("([Flag]=dbo.F())")]
    [TestCase("([Flag] IN (SELECT Flag FROM dbo.T))")]
    [TestCase("([Flag]=1 OR 1=1)")]
    [TestCase("([Flag]=1")]
    public void DeclinesUnavailableOrUnsupportedFilters(string? sql) =>
        Assert.That(IndexFilter.Predicate(sql), Is.Null);
}
