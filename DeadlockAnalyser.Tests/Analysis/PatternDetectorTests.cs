using DeadlockAnalyser.Core.Analysis;
using NUnit.Framework;
using static DeadlockAnalyser.Tests.Analysis.AnalysisFixture;

namespace DeadlockAnalyser.Tests.Analysis;

internal class PatternDetectorTests
{
    [TestCase("keylock", "CX", "convert", DeadlockPattern.BookmarkLookup)]
    [TestCase("keylock", "IX", "convert", DeadlockPattern.OppositeKeys)]
    [TestCase("ridlock", null, "wait", DeadlockPattern.HeapLookup)]
    [TestCase("pagelock", null, "wait", DeadlockPattern.PageLock)]
    [TestCase("exchangeEvent", null, "convert", DeadlockPattern.MixedExchange)]
    [TestCase("objectlock", null, "wait", DeadlockPattern.OppositeResources)]
    [TestCase("objectlock", null, "convert", DeadlockPattern.Conversion)]
    [TestCase("threadpool", null, "wait", DeadlockPattern.CircularWait)]
    public void ClassifiesWithoutFormattingReport(string type, string? index, string request, DeadlockPattern expected)
    {
        Assert.That(PatternDetector.Detect(new(Cycle(type, index, request))), Is.EqualTo(expected));
    }

    [Test]
    public void QueuedOwnerSuppressesLookupAndWriterAdvice()
    {
        var path = Cycle();
        var owner = path[0].Owner;
        path[0] = path[0] with { Owner = owner with { Request = owner.Request with { RequestType = "wait" } } };
        var facts = new CycleFacts(path);
        Assert.That(PatternDetector.Detect(facts), Is.EqualTo(DeadlockPattern.QueuedLock));
        var advice = RecommendationBuilder.Build(DeadlockPattern.QueuedLock, facts, null);
        Assert.That(advice.Single().Title, Does.Contain("original lock requests"));
        Assert.That(advice.Single().Code, Is.Null);
    }

    [Test]
    public void RangeProtectionTakesPriorityOverGenericOrdering()
    {
        var path = Cycle("objectlock", null);
        var owner = path[0].Owner;
        path[0] = path[0] with { Owner = owner with { Request = owner.Request with { Mode = "RangeS-S" } } };
        var facts = new CycleFacts(path);
        Assert.That(PatternDetector.Detect(facts), Is.EqualTo(DeadlockPattern.KeyRange));
        Assert.That(RecommendationBuilder.Build(DeadlockPattern.KeyRange, facts, null)[0].Reason,
            Does.Contain("SERIALIZABLE"));
    }

    [Test]
    public void PureExchangeDoesNotRecommendLockChanges()
    {
        var path = Cycle("exchangeEvent", null);
        var second = path[1].Resource;
        path[1] = path[1] with { Resource = second with { Resource = second.Resource with { Type = "exchangeEvent" } } };
        var facts = new CycleFacts(path);
        Assert.That(PatternDetector.Detect(facts), Is.EqualTo(DeadlockPattern.ParallelExchange));
        var advice = RecommendationBuilder.Build(DeadlockPattern.ParallelExchange, facts, null);
        Assert.That(advice.Single().Code, Is.EqualTo("OPTION (MAXDOP 1)"));
    }

    [Test]
    public void PageConversionRequiresEvidenceBeforeSuggestingUpdateLock()
    {
        var path = Cycle("pagelock", null);
        var waiter = path[0].Waiter;
        path[0] = path[0] with { Waiter = waiter with { Request = waiter.Request with { RequestType = "convert" } } };
        var facts = new CycleFacts(path);
        Assert.That(PatternDetector.Detect(facts), Is.EqualTo(DeadlockPattern.PageConversion));
        var advice = RecommendationBuilder.Build(DeadlockPattern.PageConversion, facts, null);
        Assert.That(advice[0].Title, Does.Contain("page"));
        Assert.That(advice.All(a => a.Code == null), Is.True);
    }
}
