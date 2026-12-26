namespace DeadlockAnalyser.Core.Sources;

public sealed record SqlObjectAddress(string Server, string Database, string Schema, string Name,
    int? ExpectedDatabaseId = null)
{
    public string DisplayName => $"{Server} / {Database}.{Schema}.{Name}";
}
