using System.Text;
using System.Xml.Linq;
using System.Xml;
using DeadlockAnalyser.Infrastructure.Xml;
using NUnit.Framework;

namespace DeadlockAnalyser.Tests.Infrastructure.Xml;

public class DeadlockXmlReaderTests
{
    private readonly DeadlockXmlReader reader = new();
    private const string Graph = """
        <deadlock>
          <victim-list><victimProcess id="p1"/></victim-list>
          <process-list><process id="p1"/><process id="p2"/></process-list>
          <resource-list><keylock/></resource-list>
        </deadlock>
        """;

    private static MemoryStream Input(string xml) => new(Encoding.UTF8.GetBytes(xml));

    [Test]
    public void ReadsUtf16FromCurrentPositionAndLeavesStreamOpen()
    {
        using var input = new MemoryStream([0, 0, .. Encoding.Unicode.GetPreamble(), .. Encoding.Unicode.GetBytes(Graph)]);
        input.Position = 2;
        Assert.That(reader.Read(input, out var repaired), Has.Length.EqualTo(1));
        Assert.That(repaired, Is.False);
        Assert.That(input.CanRead, Is.True);
    }

    [Test]
    public void RejectsDtdInEscapedReport()
    {
        var value = new XElement("value", "<!DOCTYPE deadlock>" + Graph);
        using var input = Input($"<event><data name='xml_report'>{value}</data></event>");
        Assert.Throws<XmlException>(() => reader.Read(input, out _));
    }

    [Test]
    public void ReadsLegacyList()
    {
        var legacy = XElement.Parse(Graph);
        legacy.Element("victim-list")!.Remove();
        legacy.SetAttributeValue("victim", "p2");
        var graphs = reader.Read(Input($"<deadlock-list>{legacy}{Graph}</deadlock-list>"), out _);
        Assert.That(graphs.Select(g => g.Victims.Single()), Is.EqualTo(new[] { "p2", "p1" }));
    }

    [TestCase(true)]
    [TestCase(false)]
    public void ReadsEvent(bool escaped)
    {
        var value = escaped ? new XElement("value", Graph) : new XElement("value", XElement.Parse(Graph));
        Assert.That(reader.Read(Input($"<event><data name='xml_report'>{value}</data></event>"), out _), Has.Length.EqualTo(1));
    }

    [Test]
    public void RecoversOnlyKnownListEnding()
    {
        var xml = $"<deadlock-list>{Graph}{Graph}<<deadlock-list>\r\n";
        using var stream = Input(xml);
        var graphs = reader.Read(stream, out var repaired);
        Assert.That(repaired, Is.True);
        Assert.That(graphs, Has.Length.EqualTo(2));
        Assert.That(stream.ToArray(), Is.EqualTo(Encoding.UTF8.GetBytes(xml)));
    }

    [TestCase("<deadlock-list><bad>" + Graph + "<<deadlock-list>")]
    [TestCase("<deadlock-list>" + Graph + "<<deadlock-list>junk")]
    [TestCase("<!DOCTYPE deadlock-list><deadlock-list>" + Graph + "<<deadlock-list>")]
    public void RejectsOtherCorruption(string xml) =>
        Assert.Throws<XmlException>(() => reader.Read(Input(xml), out _));

    [TestCase("<other/>")]
    [TestCase("<deadlock/>")]
    public void RejectsMissingData(string xml) =>
        Assert.Throws<InvalidDataException>(() => reader.Read(Input(xml), out _));

    [TestCase("<deadlock>")]
    [TestCase("<!DOCTYPE deadlock>" + Graph)]
    public void RejectsInvalidOrUnsafeXml(string xml) =>
        Assert.Throws<XmlException>(() => reader.Read(Input(xml), out _));
}
