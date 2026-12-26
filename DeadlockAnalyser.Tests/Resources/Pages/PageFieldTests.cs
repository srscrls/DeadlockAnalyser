using DeadlockAnalyser.Core.Resources.Pages;
using NUnit.Framework;

namespace DeadlockAnalyser.Tests.Resources.Pages;

public class PageFieldTests
{
    [Test]
    public void GroupsDecodedFieldsByPhysicalSlotAndIgnoresMemoryDumps()
    {
        var rows = PageField.Records([
            new("PAGE HEADER:", "Slot 1 Offset 0x72", "Record Type", "PRIMARY_RECORD"),
            new("Slot 1 Offset 0x72", "Memory Dump", "", "0000"),
            new("Slot 1 Offset 0x72", "Slot 1 Column 1 Offset 0x4", "Id", "2"),
            new("Slot 0 Offset 0x60", "Slot 0 Column 1 Offset 0x4", "Id", "1"),
            new("Slot 0 Offset 0x60", "Slot 0 Column 2 Offset 0x8", "Counter", "0"),
            new("Slot 0 Offset 0x60", "Slot 0 Offset 0x0", "KeyHashValue", "(abc)")
        ]);
        Assert.That(rows.Rows.Count, Is.EqualTo(2));
        Assert.That(rows.Columns.Count, Is.EqualTo(3));
        Assert.That(rows.Rows[0]["Id"], Is.EqualTo("1"));
        Assert.That(rows.Rows[0]["Counter"], Is.EqualTo("0"));
        Assert.That(rows.Rows[1]["Slot"], Is.EqualTo(1));
        Assert.That(rows.Rows[1]["Id"], Is.EqualTo("2"));
    }

    [Test]
    public void RetainsSlotColumnWithoutReplacingPhysicalSlot()
    {
        var rows = PageField.Records([new("Slot 7 Offset 0x60", "Slot 7 Column 1", "Slot", "A")]);
        Assert.That(rows.Rows[0]["Slot"], Is.EqualTo(7));
        Assert.That(rows.Rows[0]["Slot (column)"], Is.EqualTo("A"));
    }

    [Test]
    public void HeaderOnlyDoesNotInventRecords()
    {
        var header = new PageField("PAGE HEADER:", "Page @0x00", "m_slotCnt", "3");
        Assert.That(header.Header, Is.True);
        Assert.That(PageField.Records([header]).Rows.Count, Is.Zero);
    }
}
