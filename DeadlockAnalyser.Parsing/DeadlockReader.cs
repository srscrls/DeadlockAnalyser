using System.Xml.Linq;
using System.Xml;
using DeadlockAnalyser.Core.Models;

namespace DeadlockAnalyser.Parsing;

public static class DeadlockReader
{
    public static DeadlockGraph[] Read(Stream input) => Read(input, out _);

    public static DeadlockGraph[] Read(Stream input, out bool repairedClosingTag)
    {
        repairedClosingTag = false;
        var start = input.CanSeek ? input.Position : 0;
        var settings = new XmlReaderSettings
        {
            DtdProcessing = DtdProcessing.Prohibit,
            XmlResolver = null,
            MaxCharactersInDocument = 32 * 1024 * 1024
        };
        XDocument document;
        try
        {
            using var reader = XmlReader.Create(input, settings);
            document = XDocument.Load(reader);
        }
        catch (XmlException) when (input.CanSeek && input.Length - start <= settings.MaxCharactersInDocument)
        {
            // Retry only the known export typo at EOF. Validate the entire corrected document.
            input.Position = start;
            using var source = new StreamReader(input, new System.Text.UTF8Encoding(false, true),
                detectEncodingFromByteOrderMarks: true, leaveOpen: true);
            string xml;
            try { xml = source.ReadToEnd().TrimEnd(' ', '\t', '\r', '\n'); }
            catch (System.Text.DecoderFallbackException ex)
            {
                throw new InvalidDataException("Invalid XML encoding.", ex);
            }

            const string brokenEnd = "<<deadlock-list>";
            if (!xml.EndsWith(brokenEnd, StringComparison.Ordinal)) throw;
            using var corrected = new StringReader(xml[..^brokenEnd.Length] + "</deadlock-list>");
            using var retry = XmlReader.Create(corrected, settings);
            document = XDocument.Load(retry);
            repairedClosingTag = true;
        }
        var graphs = document.Descendants().Where(e => e.Name.LocalName == "deadlock")
            .Select(ParseGraph).ToList();

        // Some Extended Events exports store the report as escaped XML.
        foreach (var value in document.Descendants().Where(e => e.Name.LocalName == "value"
            && !e.HasElements && e.Parent?.Attribute("name")?.Value == "xml_report"))
        {
            using var text = new StringReader(value.Value);
            using var nested = XmlReader.Create(text, settings);
            graphs.AddRange(XDocument.Load(nested).Descendants()
                .Where(e => e.Name.LocalName == "deadlock").Select(ParseGraph));
        }

        return graphs.Count > 0 ? graphs.ToArray()
            : throw new InvalidDataException("No SQL Server deadlock graph was found.");
    }

    private static IEnumerable<XElement> Children(XElement element, string name) =>
        element.Elements().Where(e => e.Name.LocalName == name);

    private static string Id(XElement element) =>
        (string?)element.Attribute("id") is { Length: > 0 } id ? id
            : throw new InvalidDataException($"Missing ID on {element.Name.LocalName}.");

    private static DeadlockGraph ParseGraph(XElement graph)
    {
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

    private static Dictionary<string, string> Attributes(XElement element) =>
        element.Attributes().Where(a => !a.IsNamespaceDeclaration)
            .ToDictionary(a => a.Name.ToString(), a => a.Value);

    private static LockRequest[] Requests(XElement resource, string role) =>
        Children(resource, role + "-list").SelectMany(list => Children(list, role))
            .Select(e => new LockRequest(Id(e), (string?)e.Attribute("mode"),
                (string?)e.Attribute("requestType"))).ToArray();
}
