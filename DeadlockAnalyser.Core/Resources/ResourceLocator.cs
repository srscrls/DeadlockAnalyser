using DeadlockAnalyser.Core.Models;

namespace DeadlockAnalyser.Core.Resources;

public sealed record ResourceLocator(Resource Resource, string? Database, int? DatabaseId,
    int? ObjectId, long? HobtId, int? FileId, int? PageId, string? Schema, string? Table)
{
    public static ResourceLocator From(DeadlockGraph graph, Resource r)
    {
        string? Attr(string name) => r.Attributes.GetValueOrDefault(name);
        int? Number(string name) => int.TryParse(Attr(name), out var n) ? n : null;
        var parts = r.ObjectName?.Split('.').Reverse().Select(p => p.Trim('[', ']')).ToArray() ?? [];
        var database = parts.ElementAtOrDefault(2);
        var dbid = Number("dbid");
        if (string.IsNullOrEmpty(database) || Guid.TryParse(database, out _))
        {
            var matches = graph.Processes.Where(p => dbid != null && p.Attributes.GetValueOrDefault("currentdb") == Attr("dbid"))
                .Select(p => p.Attributes.GetValueOrDefault("currentdbname")).OfType<string>().Distinct().ToArray();
            if (matches.Length == 1) database = matches[0];
        }
        var obj = Number("objid") ?? Number("objectid");
        if (r.Type == "objectlock") obj ??= Number("associatedObjectId");
        string? hobt = Attr("hobtid");
        if (r.Type is "keylock" or "pagelock" or "ridlock" or "hobtlock") hobt ??= Attr("associatedObjectId");
        return new(r, database, dbid, obj, long.TryParse(hobt, out var h) && h > 0 ? h : null,
            Number("fileid"), Number("pageid"), parts.ElementAtOrDefault(1), parts.FirstOrDefault());
    }

    public string? CheckTarget(string database, int id)
    {
        if (Resource.IsExchange) return "An exchange is a parallel execution dependency, not a storage resource.";
        if (DatabaseId.HasValue && DatabaseId != id ||
            !string.IsNullOrEmpty(Database) && !string.Equals(Database, database, StringComparison.OrdinalIgnoreCase))
            return "Database identity differs from the capture.";
        if (PageId.HasValue != FileId.HasValue || FileId is <= 0 || PageId is < 0)
            return "The file and page identifiers are incomplete or invalid.";
        if (ObjectId == null && HobtId == null && PageId == null)
            return "No usable physical identifier.";
        return null;
    }
}
