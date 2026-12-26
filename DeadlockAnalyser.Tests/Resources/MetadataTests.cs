using DeadlockAnalyser.Core.Models;
using DeadlockAnalyser.Core.Overview;
using DeadlockAnalyser.Core.Resources;
using NUnit.Framework;

namespace DeadlockAnalyser.Tests.Resources;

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

    [TestCase("pagelock", "456", true)]
    [TestCase("ridlock", "456", true)]
    [TestCase("pagelock", "0", false)]
    [TestCase("exchangeEvent", "456", false)]
    [TestCase("keylock", "456", false)]
    public void OnlyUsablePageAddressesOrMatchedKeysAreClickable(string type, string page, bool clickable)
    {
        var resource = Locate(type, new() { ["fileid"] = "1", ["pageid"] = page }).Resource;
        var details = new GraphDetails(new([], [], [resource, resource])).Resources;
        Assert.That(details[1].CanOpen, Is.EqualTo(clickable));
        Assert.That(details[1].Label, Does.StartWith("R2 · "));
    }

    [Test]
    public void PageRequiresFileAndCarriesAssociatedHobt()
    {
        var page = Locate("pagelock", new() { ["fileid"] = "2", ["pageid"] = "456", ["associatedObjectId"] = "72057596194848768" });
        Assert.That(page.FileId, Is.EqualTo(2));
        Assert.That(page.PageId, Is.EqualTo(456));
        Assert.That(page.HobtId, Is.EqualTo(72057596194848768L));
        Assert.That((page with { FileId = null }).CheckTarget("Sales", 9), Is.Not.Null);
    }

    [Test]
    public void ChecksDatabaseIdentityBeforePhysicalLookup()
    {
        var target = Locate("objectlock", new() { ["objid"] = "54" });
        Assert.That(target.Database, Is.EqualTo("Sales"));
        Assert.That(target.CheckTarget("Sales", 9), Is.Null);
        Assert.That(target.CheckTarget("Sales", 5), Is.Not.Null);
        Assert.That(target.CheckTarget("Dev", 9), Is.Not.Null);
        Assert.That(target.CheckTarget("Dev", 5), Is.Not.Null);
    }

    [Test]
    public void ExchangeAndMissingIdsAreNotPhysicalMatches()
    {
        Assert.That(Locate("exchangeEvent", new()).CheckTarget("Sales", 9), Is.Not.Null);
        Assert.That(Locate("keylock", new()).CheckTarget("Sales", 9), Is.Not.Null);
    }
}
