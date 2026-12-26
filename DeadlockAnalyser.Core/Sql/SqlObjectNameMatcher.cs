namespace DeadlockAnalyser.Core.Sql;

public static class SqlObjectNameMatcher
{
    // Resource-to-resource comparisons retain ordinal identity, including qualification.
    public static bool SameObject(string? first, string? second) =>
        SqlObjectNameParser.Parse(first) is { } id && id == SqlObjectNameParser.Parse(second);

    public static bool SameDependency(SqlObjectName expected, string? captured) =>
        SqlObjectNameParser.Parse(captured) is { } actual &&
        string.Equals(expected.Server, actual.Server, StringComparison.OrdinalIgnoreCase) &&
        string.Equals(expected.Database, actual.Database, StringComparison.OrdinalIgnoreCase) &&
        string.Equals(expected.Schema, actual.Schema, StringComparison.OrdinalIgnoreCase) &&
        string.Equals(expected.Name, actual.Name, StringComparison.OrdinalIgnoreCase);

    internal static bool Matches(IEnumerable<string> reference, string captured) =>
        Matches(SqlObjectNameParser.FromParts(reference.ToArray()), SqlObjectNameParser.Parse(captured));

    // SQL can omit qualifiers. Every qualifier supplied by both sides must agree.
    internal static bool Matches(SqlObjectName? reference, SqlObjectName? captured)
    {
        static bool Compatible(string? a, string? b) =>
            a == null || b == null || a.Equals(b, StringComparison.OrdinalIgnoreCase);
        return reference != null && captured != null &&
            reference.Name.Equals(captured.Name, StringComparison.OrdinalIgnoreCase) &&
            Compatible(reference.Schema, captured.Schema) && Compatible(reference.Database, captured.Database) &&
            Compatible(reference.Server, captured.Server);
    }
}
