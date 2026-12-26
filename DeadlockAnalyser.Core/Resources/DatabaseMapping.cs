namespace DeadlockAnalyser.Core.Resources;

public sealed record DatabaseMapping(string Source, int SourceId, string Server, string Target, int TargetId)
{
    public string Label => $"{Source} ({SourceId}) → {Target} ({TargetId})";

    public static bool CanMap(IEnumerable<ResourceLocator> resources)
    {
        var identified = resources.Where(r => r.DatabaseId != null).ToArray();
        return identified.Select(r => (r.Database, r.DatabaseId)).Distinct().Count() == 1 &&
            !string.IsNullOrWhiteSpace(identified[0].Database) &&
            identified.Any(r => r.HobtId != null || r.ObjectId != null);
    }

    public bool Matches(string? database) =>
        string.Equals(database, Source, StringComparison.OrdinalIgnoreCase);

    public ResourceLocator Resolve(ResourceLocator original, string server)
    {
        if (server != Server || original.DatabaseId != SourceId || !Matches(original.Database) ||
            original.HobtId == null && original.ObjectId == null)
            throw new InvalidOperationException("The resource does not belong to this restored database mapping.");
        return original with { Database = Target, DatabaseId = TargetId };
    }
}
