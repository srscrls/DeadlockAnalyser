using DeadlockAnalyser.Core.Models;
using DeadlockAnalyser.Core.Overview;
using DeadlockAnalyser.Core.Sql;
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
    private sealed record SharedSource(Participant Owner, int Frame, SqlSource Source);
    private readonly Dictionary<Participant, Dictionary<int, SharedSource>> shared = new(ReferenceEqualityComparer.Instance);

    public SqlSource? SelectedSource(Participant participant, int frame) =>
        choices.GetValueOrDefault(participant)?.GetValueOrDefault(frame) ??
        shared.GetValueOrDefault(participant)?.GetValueOrDefault(frame)?.Source;

    // An explicit choice (including captured SQL) always wins over another worker's definition.
    private bool ShareSource(Participant participant, int frame, Participant owner, int index, SqlSource? source)
    {
        if (choices.GetValueOrDefault(participant)?.ContainsKey(frame) == true) return false;
        var previous = shared.GetValueOrDefault(participant)?.GetValueOrDefault(frame);
        if (source == null)
        {
            // Resetting one worker must not revoke a definition supplied by another worker.
            if (previous == null || !ReferenceEquals(previous.Owner, owner) || previous.Frame != index) return false;
            return shared[participant].Remove(frame);
        }
        if (!shared.TryGetValue(participant, out var frames)) shared[participant] = frames = [];
        frames[frame] = new(owner, index, source);
        return previous?.Source != source;
    }

    public void SelectSource(Participant participant, int frame, SqlSource source)
    {
        if (!choices.TryGetValue(participant, out var frames)) choices[participant] = frames = [];
        frames[frame] = source;
        shared.GetValueOrDefault(participant)?.Remove(frame);
        if ((uint)frame < participant.Frames.Length && ProcedureAddress.Named(participant.Frames[frame]))
        {
            pending.RemoveAll(item => ReferenceEquals(item.Process, participant) && item.Frame == frame);
            pending.Add((participant, frame));
        }
    }

    private readonly List<(Participant Process, int Frame)> pending = [];

    // A batch can contain unrelated reports with identical procedure names and SPIDs.
    // Apply only new choices from this graph, in selection order.
    public HashSet<Participant> ShareProcedures(GraphDetails graph)
    {
        var changed = new HashSet<Participant>(ReferenceEqualityComparer.Instance);
        if (pending.Count == 0) return changed;
        var workers = graph.Processes.ToDictionary<ProcessDetails, Participant>(w => w.Process, ReferenceEqualityComparer.Instance);
        foreach (var (process, index) in pending)
        {
            if (!workers.TryGetValue(process, out var worker)) continue;
            var frame = process.Frames[index];
            var address = ProcedureAddress.Address(worker, frame);
            if (address.Database.Length == 0) continue;
            var source = choices[process][index];
            var definition = ProcedureAddress.DefinesProcedure(source, address.Schema, address.Name) ? source : null;
            foreach (var peer in graph.Processes)
            {
                for (int i = 0; i < peer.Process.Frames.Length; i++)
                {
                    var other = peer.Process.Frames[i];
                    if (SqlObjectNameMatcher.SameObject(frame.Procedure, other.Procedure) &&
                        ProcedureAddress.Address(peer, other) == address &&
                        ShareSource(peer.Process, i, process, index, definition))
                        changed.Add(peer.Process);
                }
            }
        }
        pending.RemoveAll(item => workers.ContainsKey(item.Process));
        return changed;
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
