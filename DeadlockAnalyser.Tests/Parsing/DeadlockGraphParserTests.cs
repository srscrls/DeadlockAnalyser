using System.Xml.Linq;
using DeadlockAnalyser.Core.Parsing;
using NUnit.Framework;

namespace DeadlockAnalyser.Tests.Parsing;

public class DeadlockGraphParserTests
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

    [Test]
    public void ReadsDetails()
    {
        var graph = DeadlockGraphParser.Parse(XElement.Parse(Graph));
        Assert.That(graph.Victims.Single(), Is.EqualTo("p1"));
        Assert.That(graph.Processes[0].Frames.Single().Sql, Is.EqualTo("SELECT 1"));
        Assert.That(graph.Processes[1].InputBuffer, Is.EqualTo("UPDATE T SET x=1"));
        Assert.That(graph.Resources.Single().Owners.Single().Mode, Is.EqualTo("X"));
        Assert.That(graph.Resources.Single().Waiters.Single().ProcessId, Is.EqualTo("p1"));
    }

    [Test]
    public void PreservesNamespacedResourcesAndDeduplicatesVictims()
    {
        var element = XElement.Parse(Graph.Replace("<deadlock>", "<deadlock xmlns='urn:sql' victim='p1'>"));
        var graph = DeadlockGraphParser.Parse(element);
        Assert.That(graph.Victims, Is.EqualTo(new[] { "p1" }));
        Assert.That(graph.Resources.Single().ObjectName, Is.EqualTo("db.dbo.T"));
    }

    [TestCase("<deadlock-list/>")]
    [TestCase("<deadlock/>")]
    [TestCase("<deadlock><process-list><process/></process-list><resource-list><keylock/></resource-list></deadlock>")]
    public void RejectsInvalidGraph(string xml) =>
        Assert.Throws<InvalidDataException>(() => DeadlockGraphParser.Parse(XElement.Parse(xml)));
}
