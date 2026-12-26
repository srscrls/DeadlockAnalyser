using System.Data.Common;
using DeadlockAnalyser.Core.Caching;
using DeadlockAnalyser.Core.Inspection;
using DeadlockAnalyser.Core.Interfaces;
using DeadlockAnalyser.Core.Overview;
using DeadlockAnalyser.Core.Sources;
using DeadlockAnalyser.ViewModels.Sources;

namespace DeadlockAnalyser.ViewModels.Overview;

public sealed class ProcedureLookup(ISqlDefinitionReader reader)
{
    public async Task<string> InspectAsync(GraphDetails graph, ResolutionCache cache, string server,
        bool cachedOnly, Action<LockEntry, StatementLock?> publish, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var rows = LockRow.Build(graph);
        if (!cachedOnly)
        {
            // Build the request list on the caller's context. Concurrent reads never mutate the cache.
            var addresses = rows.SelectMany(row => row.Worker.Process.Frames
                .Where((frame, index) => ProcedureAddress.Named(frame) &&
                    cache.SelectedSource(row.Worker.Process, index) == null)
                .Select(frame => ProcedureAddress.Address(row.Worker, frame)))
                .Distinct()
                .Where(a => cache.Definition(server, a.Database, a.Schema, a.Name) == null)
                .ToArray();
            using var limit = new SemaphoreSlim(3);
            async Task<string?> Read(string db, string schema, string name)
            {
                await limit.WaitAsync(token).ConfigureAwait(false);
                try
                {
                    return await Task.Run(() => reader.ReadAsync(server, cache.DatabaseFor(db), schema,
                        name, token, cache.Mapping?.TargetId), token);
                }
                catch (Exception ex) when (ex is DbException or InvalidOperationException or ArgumentException
                    or TimeoutException or OperationCanceledException)
                {
                    token.ThrowIfCancellationRequested();
                    return null;
                }
                finally { limit.Release(); }
            }

            var texts = await Task.WhenAll(addresses.Select(a => Read(a.Database, a.Schema, a.Name)));
            token.ThrowIfCancellationRequested();
            for (int i = 0; i < addresses.Length; i++)
            {
                var (db, schema, name) = addresses[i];
                if (texts[i] is { } text) cache.Remember(server, db, schema, name, text);
            }
        }

        async Task<(LockEntry[] Locks, StackInspection Stack, bool Complete)> Inspect(LockRow row)
        {
            var worker = row.Worker;
            var frames = FrameSources.Frames(worker);
            var definitions = FrameSources.Resolve(cache, worker, server).Select(s => s.Definition).ToArray();
            bool complete = !frames.Where((f, i) => ProcedureAddress.Named(f) && definitions[i] == null).Any();
            var locks = row.Held.Concat(row.Requested).ToArray();
            var stack = await Task.Run(() => new StackInspection(frames, definitions, locks, worker.Process.InputBuffer), token);
            return (locks, stack, complete && stack.Sources.All(s => s.Match != StatementMatch.Unverified));
        }

        var results = await Task.WhenAll(rows.Select(Inspect));
        token.ThrowIfCancellationRequested();
        foreach (var result in results)
            foreach (var entry in result.Locks)
                publish(entry, result.Stack.Matches.GetValueOrDefault(entry));

        int named = rows.Count(r => r.Worker.HasProcedure);
        int matched = rows.Where((r, i) => r.Worker.HasProcedure && results[i].Complete).Count();
        return named == 0 || cachedOnly && matched != named ? "" :
            $"Procedure matches · {matched}/{named} workers" + (matched == named ? "" : " · Some frames unavailable");
    }
}
