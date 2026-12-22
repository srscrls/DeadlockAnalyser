namespace DeadlockAnalyser.Core;

// Owned by one Overview and accessed on the WPF dispatcher. A new import starts a new cache.
public sealed class ResolutionCache
{
    private readonly Dictionary<DeadlockGraph, Dictionary<string, Dictionary<int, string>>> keys =
        new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<(string, string, string, string), string> definitions = [];

    private Dictionary<int, string> Values(DeadlockGraph graph, string server)
    {
        if (!keys.TryGetValue(graph, out var servers)) keys[graph] = servers = [];
        if (!servers.TryGetValue(server, out var values)) servers[server] = values = [];
        return values;
    }

    public IReadOnlyDictionary<int, string> Keys(DeadlockGraph graph, string server) => Values(graph, server);

    public void RememberKey(DeadlockGraph graph, string server, int number, string value) =>
        Values(graph, server)[number] = value;

    public void Invalidate(DeadlockGraph graph, string server,
        IEnumerable<(string Database, string Schema, string Name)> procedures)
    {
        if (keys.TryGetValue(graph, out var servers)) servers.Remove(server);
        foreach (var (db, schema, name) in procedures)
            definitions.Remove((server, db, schema, name));
    }

    public string? Definition(string server, string db, string schema, string name) =>
        definitions.GetValueOrDefault((server, db, schema, name));

    public void Remember(string server, string db, string schema, string name, string text) =>
        definitions[(server, db, schema, name)] = text;
}
