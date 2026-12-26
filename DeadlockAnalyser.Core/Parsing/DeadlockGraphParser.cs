using System.Xml.Linq;
using DeadlockAnalyser.Core.Models;

namespace DeadlockAnalyser.Core.Parsing;

public static class DeadlockGraphParser
{
    public static DeadlockGraph Parse(XElement graph)
    {
        ArgumentNullException.ThrowIfNull(graph);
        if (graph.Name.LocalName != "deadlock")
            throw new InvalidDataException("Expected a deadlock element.");

        var victims = Children(graph, "victim-list").SelectMany(v => Children(v, "victimProcess"))
            .Select(Id).ToList();
        if ((string?)graph.Attribute("victim") is { Length: > 0 } legacy)
            victims.Add(legacy);

        var processes = Children(graph, "process-list").SelectMany(p => Children(p, "process"))
            .Select(p => new Participant(Id(p), (string?)p.Attribute("spid"),
                (string?)p.Attribute("hostname"), (string?)p.Attribute("clientapp"),
                Children(p, "inputbuf").FirstOrDefault()?.Value.Trim(),
                Children(p, "executionStack").SelectMany(s => Children(s, "frame"))
                    .Select(f => new Frame((string?)f.Attribute("procname"),
                        (string?)f.Attribute("line"), f.Value.Trim())).ToArray())
                { Attributes = Attributes(p) }).ToArray();

        var resources = Children(graph, "resource-list").SelectMany(r => r.Elements())
            .Select(r => new Resource(r.Name.LocalName, (string?)r.Attribute("id"),
                (string?)r.Attribute("objectname"), (string?)r.Attribute("indexname"),
                Requests(r, "owner"), Requests(r, "waiter"))
                { Attributes = Attributes(r) }).ToArray();

        if (processes.Length == 0 || resources.Length == 0)
            throw new InvalidDataException("A graph is missing processes or resources.");

        return new(victims.Distinct().ToArray(), processes, resources);
    }

    private static IEnumerable<XElement> Children(XElement element, string name) =>
        element.Elements().Where(e => e.Name.LocalName == name);

    private static string Id(XElement element) =>
        (string?)element.Attribute("id") is { Length: > 0 } id ? id
            : throw new InvalidDataException($"Missing ID on {element.Name.LocalName}.");

    private static Dictionary<string, string> Attributes(XElement element) =>
        element.Attributes().Where(a => !a.IsNamespaceDeclaration)
            .ToDictionary(a => a.Name.ToString(), a => a.Value);

    private static LockRequest[] Requests(XElement resource, string role) =>
        Children(resource, role + "-list").SelectMany(list => Children(list, role))
            .Select(e => new LockRequest(Id(e), (string?)e.Attribute("mode"),
                (string?)e.Attribute("requestType"))).ToArray();
}
