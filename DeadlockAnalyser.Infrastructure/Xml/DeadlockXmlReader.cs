using System.Xml;
using System.Xml.Linq;
using DeadlockAnalyser.Core.Interfaces;
using DeadlockAnalyser.Core.Models;
using DeadlockAnalyser.Core.Parsing;

namespace DeadlockAnalyser.Infrastructure.Xml;

public sealed class DeadlockXmlReader : IDeadlockXmlReader
{
    public DeadlockGraph[] Read(Stream input, out bool repairedClosingTag, CancellationToken token = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        token.ThrowIfCancellationRequested();
        var settings = new XmlReaderSettings
        {
            DtdProcessing = DtdProcessing.Prohibit,
            XmlResolver = null,
            MaxCharactersInDocument = 32 * 1024 * 1024
        };
        var document = Load(input, settings, out repairedClosingTag);
        var graphs = ParseGraphs(document, token).ToList();

        // Some Extended Events exports store the report as escaped XML.
        foreach (var value in document.Descendants().Where(e => e.Name.LocalName == "value"
            && !e.HasElements && e.Parent?.Attribute("name")?.Value == "xml_report"))
        {
            token.ThrowIfCancellationRequested();
            using var text = new StringReader(value.Value);
            using var nested = XmlReader.Create(text, settings);
            graphs.AddRange(ParseGraphs(XDocument.Load(nested), token));
        }

        token.ThrowIfCancellationRequested();
        return graphs.Count > 0 ? graphs.ToArray()
            : throw new InvalidDataException("No SQL Server deadlock graph was found.");
    }

    private static IEnumerable<DeadlockGraph> ParseGraphs(XDocument document, CancellationToken token)
    {
        foreach (var element in document.Descendants().Where(e => e.Name.LocalName == "deadlock"))
        {
            token.ThrowIfCancellationRequested();
            yield return DeadlockGraphParser.Parse(element);
        }
    }

    private static XDocument Load(Stream input, XmlReaderSettings settings, out bool repairedClosingTag)
    {
        repairedClosingTag = false;
        var start = input.CanSeek ? input.Position : 0;
        try
        {
            using var reader = XmlReader.Create(input, settings);
            return XDocument.Load(reader);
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
            var document = XDocument.Load(retry);
            repairedClosingTag = true;
            return document;
        }
    }
}
