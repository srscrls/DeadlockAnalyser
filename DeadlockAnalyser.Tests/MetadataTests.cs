using DeadlockAnalyser.Core;
using NUnit.Framework;

namespace DeadlockAnalyser.Tests;

public class MetadataTests
{
    private static ResourceLocator Locate(string type, Dictionary<string, string> attributes)
    {
        attributes.Add("dbid", "9");
        var worker = new Participant("a", "60", null, null, null, [])
        {
            Attributes = new Dictionary<string, string> { ["currentdb"] = "9", ["currentdbname"] = "Sales" }
        };
        var resource = new Resource(type, "lock123", "dbo.Orders", null, [], []) { Attributes = attributes };
        return ResourceLocator.From(new([], [worker], [resource]), resource);
    }

    [Test]
    public void DistinguishesObjectIdFromHobt()
    {
        var obj = Locate("objectlock", new() { ["objid"] = "1024", ["associatedObjectId"] = "1024" });
        Assert.That(obj.ObjectId, Is.EqualTo(1024));
        Assert.That(obj.HobtId, Is.Null);
        var key = Locate("keylock", new() { ["hobtid"] = "72057596194848768" });
        Assert.That(key.HobtId, Is.EqualTo(72057596194848768L));
        Assert.That(key.ObjectId, Is.Null);
    }

    [Test]
    public void PageRequiresFileAndCarriesAssociatedHobt()
    {
        var page = Locate("pagelock", new() { ["fileid"] = "2", ["pageid"] = "456", ["associatedObjectId"] = "72057596194848768" });
        Assert.That(page.FileId, Is.EqualTo(2));
        Assert.That(page.PageId, Is.EqualTo(456));
        Assert.That(page.HobtId, Is.EqualTo(72057596194848768L));
        Assert.That((page with { FileId = null }).CheckTarget("Sales", 9, false), Is.Not.Null);
    }

    [Test]
    public void ChecksDatabaseIdentityBeforePhysicalLookup()
    {
        var target = Locate("objectlock", new() { ["objid"] = "54" });
        Assert.That(target.Database, Is.EqualTo("Sales"));
        Assert.That(target.CheckTarget("Sales", 9, false), Is.Null);
        Assert.That(target.CheckTarget("Sales", 5, false), Is.Not.Null);
        Assert.That(target.CheckTarget("Dev", 9, false), Is.Not.Null);
        Assert.That(target.CheckTarget("Dev", 5, true), Is.Null);
    }

    [Test]
    public void ExchangeAndMissingIdsAreNotPhysicalMatches()
    {
        Assert.That(Locate("exchangeEvent", new()).CheckTarget("Sales", 9, true), Is.Not.Null);
        Assert.That(Locate("keylock", new()).CheckTarget("Sales", 9, false), Is.Not.Null);
    }
}
