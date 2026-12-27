using DeadlockAnalyser.Core.Models;
using DeadlockAnalyser.Core.Resources.Keys;
using DeadlockAnalyser.Core.Resources;
using DeadlockAnalyser.Core.Sources;

namespace DeadlockAnalyser.Core.Caching;

// Owned by one Overview and accessed on the WPF dispatcher. A new import starts a new cache.
public sealed class ResolutionCache
{
    public DatabaseMapping? Mapping { get; init; }

    public string DatabaseFor(string captured)
    {
        if (Mapping == null) return captured;
        if (!Mapping.Matches(captured))
            throw new InvalidOperationException("This database is outside the selected restore mapping.");
        return Mapping.Target;
    }

    private readonly Dictionary<DeadlockGraph, Dictionary<string, Dictionary<int, KeyCandidate>>> keys =
        new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<(string, string, string, string), string> definitions = [];

    // Each parsed participant belongs to one report. SPIDs and XML process IDs can repeat across imports.
    private readonly Dictionary<Participant, Dictionary<int, SqlSource>> choices = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<Participant, Dictionary<int, SqlSource>> shared = new(ReferenceEqualityComparer.Instance);

    public SqlSource? SelectedSource(Participant participant, int frame) =>
        choices.GetValueOrDefault(participant)?.GetValueOrDefault(frame) ??
        shared.GetValueOrDefault(participant)?.GetValueOrDefault(frame);

    // An explicit choice (including captured SQL) always wins over another worker's definition.
    public bool ShareSource(Participant participant, int frame, SqlSource? source)
    {
        if (choices.GetValueOrDefault(participant)?.ContainsKey(frame) == true ||
            SelectedSource(participant, frame) == source) return false;
        if (!shared.TryGetValue(participant, out var frames)) shared[participant] = frames = [];
        if (source == null) frames.Remove(frame);
        else frames[frame] = source;
        return true;
    }

    public void SelectSource(Participant participant, int frame, SqlSource source)
    {
        if (!choices.TryGetValue(participant, out var frames)) choices[participant] = frames = [];
        frames[frame] = source;
    }

    private readonly Dictionary<Participant, Dictionary<string, SqlSource>> dependencies = new(ReferenceEqualityComparer.Instance);

    public Dictionary<string, SqlSource> Dependencies(Participant participant)
    {
        if (!dependencies.TryGetValue(participant, out var sources))
            dependencies[participant] = sources = new(StringComparer.OrdinalIgnoreCase);
        return sources;
    }

    private Dictionary<int, KeyCandidate> Values(DeadlockGraph graph, string server)
    {
        if (!keys.TryGetValue(graph, out var servers)) keys[graph] = servers = [];
        if (!servers.TryGetValue(server, out var values)) servers[server] = values = [];
        return values;
    }

    public IReadOnlyDictionary<int, KeyCandidate> Keys(DeadlockGraph graph, string server) =>
        keys.TryGetValue(graph, out var servers) && servers.TryGetValue(server, out var values)
            ? values : System.Collections.ObjectModel.ReadOnlyDictionary<int, KeyCandidate>.Empty;

    public void RememberKey(DeadlockGraph graph, string server, int number, KeyCandidate value) =>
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
