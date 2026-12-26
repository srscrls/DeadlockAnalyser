using DeadlockAnalyser.Core.Sql;
namespace DeadlockAnalyser.Core.Sources;

public sealed record SqlObjectAddress(string Server, string Database, string Schema, string Name,
    int? ExpectedDatabaseId = null)
{
    public string DisplayName => $"{Server} / {new SqlObjectName(Database, Schema, Name).Qualified}";
}
