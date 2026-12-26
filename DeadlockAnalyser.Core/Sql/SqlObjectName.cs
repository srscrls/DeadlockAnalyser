namespace DeadlockAnalyser.Core.Sql;

// Components are decoded identifiers, never SQL fragments. Formatting is for labels and cache keys.
public sealed record SqlObjectName(string? Database, string? Schema, string Name, string? Server = null)
{
    public string SchemaQualified => Schema == null ? Format(Name) : $"{Format(Schema)}.{Format(Name)}";

    public string Qualified => Server != null
        ? $"{Format(Server)}.{Format(Database)}.{Format(Schema)}.{Format(Name)}"
        : Database != null ? $"{Format(Database)}.{Format(Schema)}.{Format(Name)}" : SchemaQualified;

    private static string Format(string? part)
    {
        if (part == null) return "";
        return part.IndexOfAny(['.', '[', ']', '"']) >= 0 || part.Trim() != part
            ? "[" + part.Replace("]", "]]") + "]" : part;
    }

    public static string ShortLabel(string name) => SqlObjectNameParser.Parse(name)?.SchemaQualified ?? name;

    public static string ObjectLabel(string name) => SqlObjectNameParser.Parse(name)?.Name ?? name;

    public static string WithoutDatabaseGuid(string name)
    {
        var id = SqlObjectNameParser.Parse(name);
        return id is { Server: null } && Guid.TryParse(id.Database, out _) ? id.SchemaQualified : name;
    }
}
