using System.Text;
using DeadlockAnalyser.Core.Models;
using DeadlockAnalyser.Core.Overview;
using DeadlockAnalyser.Parsing;
using NUnit.Framework;

namespace DeadlockAnalyser.Tests.Cycles;

public class ExchangeTests
{
    [Test]
    public void LinksWorkersSharingASessionByProcessId()
    {
        const string xml = """
            <deadlock>
              <victim-list><victimProcess id="b"/></victim-list>
              <process-list>
                <process id="a" spid="55" ecid="1"/>
                <process id="b" spid="55" ecid="0"><inputbuf>SELECT 42</inputbuf></process>
              </process-list>
              <resource-list>
                <exchangeEvent id="pipe" WaitType="e_waitPipeGetRow" nodeId="3" tid="0"
                    waiterType="Coordinator" ownerActivity="sentData" waiterActivity="needMoreData" spilling="false">
                  <owner-list><owner id="a"/><owner id="missing"/></owner-list>
                  <waiter-list><waiter id="b"/></waiter-list>
                </exchangeEvent>
              </resource-list>
            </deadlock>
            """;
        using var input = new MemoryStream(Encoding.UTF8.GetBytes(xml));
        var details = new GraphDetails(DeadlockReader.Read(input).Single());
        var exchange = details.Resources.Single();
        Assert.That(exchange.Resource.IsExchange, Is.True);
        Assert.That(exchange.Target, Is.EqualTo("e_waitPipeGetRow"));
        Assert.That(exchange.Detail, Is.EqualTo("Coordinator"));
        Assert.That(exchange.Resource.NodeId, Is.EqualTo("3"));
        Assert.That(exchange.Resource.Attributes["spilling"], Is.EqualTo("false"));
        Assert.That(exchange.Requests.Select(r => r.Activity),
            Is.EqualTo(new[] { "sentData", "sentData", "needMoreData" }));
        Assert.That(exchange.Requests[0].Participant!.Process.Ecid, Is.EqualTo("1"));
        Assert.That(exchange.Requests[1].Participant, Is.Null);
        var waiter = exchange.Requests[2];
        Assert.That(waiter.Request.Mode, Is.Null);
        Assert.That(waiter.Participant!.IsVictim, Is.True);
        Assert.That(waiter.Participant.Process.Ecid, Is.EqualTo("0"));
        Assert.That(waiter.Participant.Sql, Does.Contain("SELECT 42"));
    }
}
