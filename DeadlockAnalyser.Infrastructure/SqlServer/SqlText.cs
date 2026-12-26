namespace DeadlockAnalyser.Infrastructure.SqlServer;

internal static class SqlText
{
    internal static string Read(string name)
    {
        using var stream = typeof(SqlText).Assembly.GetManifestResourceStream(
            $"DeadlockAnalyser.Infrastructure.SqlServer.Queries.{name}.sql")
            ?? throw new InvalidOperationException($"Missing embedded SQL query {name}.");
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd().TrimEnd();
    }
}
