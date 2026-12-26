using System.Text;
using System.Xml.Linq;
using System.Xml;
using DeadlockAnalyser.Parsing;
using NUnit.Framework;

namespace DeadlockAnalyser.Tests.Parsing;

public class ReaderTests
{
    private const string Graph = """
        <deadlock>
          <victim-list><victimProcess id="p1"/></victim-list>
          <process-list>
            <process id="p1" spid="52"><executionStack><frame line="2">SELECT 1</frame></executionStack></process>
            <process id="p2"><inputbuf> UPDATE T SET x=1 </inputbuf></process>
          </process-list>
          <resource-list>
            <keylock objectname="db.dbo.T">
              <owner-list><owner id="p2" mode="X"/></owner-list>
              <waiter-list><waiter id="p1" mode="S"/></waiter-list>
            </keylock>
          </resource-list>
        </deadlock>
        """;

    private static MemoryStream Input(string xml) => new(Encoding.UTF8.GetBytes(xml));

    [Test]
    public void ReadsDetails()
    {
        var graph = DeadlockReader.Read(Input(Graph)).Single();
        Assert.That(graph.Victims.Single(), Is.EqualTo("p1"));
        Assert.That(graph.Processes[0].Frames.Single().Sql, Is.EqualTo("SELECT 1"));
        Assert.That(graph.Processes[1].InputBuffer, Is.EqualTo("UPDATE T SET x=1"));
        Assert.That(graph.Resources.Single().Owners.Single().Mode, Is.EqualTo("X"));
        Assert.That(graph.Resources.Single().Waiters.Single().ProcessId, Is.EqualTo("p1"));
    }

    [Test]
    public void ReadsLegacyList()
    {
        var legacy = XElement.Parse(Graph);
        legacy.Element("victim-list")!.Remove();
        legacy.SetAttributeValue("victim", "p2");
        var graphs = DeadlockReader.Read(Input($"<deadlock-list>{legacy}{Graph}</deadlock-list>"));
        Assert.That(graphs.Select(g => g.Victims.Single()), Is.EqualTo(new[] { "p2", "p1" }));
    }

    [TestCase(true)]
    [TestCase(false)]
    public void ReadsEvent(bool escaped)
    {
        var value = escaped ? new XElement("value", Graph) : new XElement("value", XElement.Parse(Graph));
        Assert.That(DeadlockReader.Read(Input($"<event><data name='xml_report'>{value}</data></event>")), Has.Length.EqualTo(1));
    }

    [Test]
    public void RecoversOnlyKnownListEnding()
    {
        var xml = $"<deadlock-list>{Graph}{Graph}<<deadlock-list>\r\n";
        using var stream = Input(xml);
        var graphs = DeadlockReader.Read(stream, out var repaired);
        Assert.That(repaired, Is.True);
        Assert.That(graphs, Has.Length.EqualTo(2));
        Assert.That(stream.ToArray(), Is.EqualTo(Encoding.UTF8.GetBytes(xml)));
    }

    [TestCase("<deadlock-list><bad>" + Graph + "<<deadlock-list>")]
    [TestCase("<deadlock-list>" + Graph + "<<deadlock-list>junk")]
    [TestCase("<!DOCTYPE deadlock-list><deadlock-list>" + Graph + "<<deadlock-list>")]
    public void RejectsOtherCorruption(string xml) =>
        Assert.Throws<XmlException>(() => DeadlockReader.Read(Input(xml)));

    [TestCase("<other/>")]
    [TestCase("<deadlock/>")]
    public void RejectsMissingData(string xml) =>
        Assert.Throws<InvalidDataException>(() => DeadlockReader.Read(Input(xml)));

    [TestCase("<deadlock>")]
    [TestCase("<!DOCTYPE deadlock>" + Graph)]
    public void RejectsInvalidOrUnsafeXml(string xml) =>
        Assert.Throws<XmlException>(() => DeadlockReader.Read(Input(xml)));
}
