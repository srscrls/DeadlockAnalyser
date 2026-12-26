using DeadlockAnalyser.Core.Caching;
using DeadlockAnalyser.Core.Inspection;
using DeadlockAnalyser.Core.Interfaces;
using DeadlockAnalyser.Core.Overview;
using DeadlockAnalyser.Core.Sources;
using DeadlockAnalyser.ViewModels.Sources;

namespace DeadlockAnalyser.ViewModels.Inspection;

// Owned by one window. Requests and cache snapshots run on the calling UI context.
public sealed class InspectionService(ISqlDependencyReader dependencyReader, ResolutionCache cache,
    string server) : IDisposable
{
    private readonly Dictionary<LockRow, Task<InspectionResult>> pending = new(ReferenceEqualityComparer.Instance);
    private CancellationTokenSource lifetime = new();
    private int revision;
    private bool disposed;

    // A later step may reuse both worker inspections. Only the latest step may publish them.
    public async Task<InspectionResult[]?> InspectAsync(params LockRow[] rows)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        int request = ++revision;
        try
        {
            var results = await Task.WhenAll(rows.Select(GetOrStart));
            return request == revision ? results : null;
        }
        catch (Exception) when (request != revision)
        {
            return null;
        }
    }

    private Task<InspectionResult> GetOrStart(LockRow row)
    {
        if (pending.TryGetValue(row, out var existing) && !existing.IsCanceled && !existing.IsFaulted)
            return existing;
        return pending[row] = Start(row, lifetime.Token);
    }

    public void Invalidate(LockRow row)
    {
        revision++;
        pending.Remove(row);
    }

    public void Reset()
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        Stop();
        lifetime = new();
    }

    private void Stop()
    {
        revision++;
        lifetime.Cancel();
        lifetime.Dispose();
        pending.Clear();
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        Stop();
    }

    private Task<InspectionResult> Start(LockRow row, CancellationToken token)
    {
        var sources = FrameSources.Resolve(cache, row.Worker, server);
        var process = row.Worker.Process;
        var frames = FrameSources.Frames(row.Worker);

        var definitions = sources.Select(s => s.Definition).ToArray();
        var locks = row.Held.Concat(row.Requested).ToArray();
        var (db, schema, name) = ProcedureAddress.Address(row.Worker, frames[0]);

        var manual = cache.Dependencies(process).ToArray();
        return Task.Run(async () =>
        {
            var stack = new StackInspection(frames, definitions, locks, process.InputBuffer);
            token.ThrowIfCancellationRequested();
            Dictionary<string, SqlSource> dependencies = new(StringComparer.OrdinalIgnoreCase);
            try
            {
                if (sources[0] is { Type: SqlSourceType.SqlServer, Address: { } address } &&
                    address == new SqlObjectAddress(server, cache.DatabaseFor(db), schema, name, cache.Mapping?.TargetId) &&
                    locks.Any(e => e.Pending && !e.Exchange && !stack.Matches.ContainsKey(e)))
                    dependencies = await dependencyReader.DependenciesAsync(address.Server, address.Database,
                        address.Schema, address.Name, token, address.ExpectedDatabaseId, db);
            }
            catch (Exception ex) when (ex is System.Data.Common.DbException or InvalidOperationException or TimeoutException or ArgumentException or OperationCanceledException)
            {
                token.ThrowIfCancellationRequested();
                stack.Sources[0] = stack.Sources[0] with { Status = stack.Sources[0].Status + " Dependency metadata unavailable." };
            }
            token.ThrowIfCancellationRequested();
            foreach (var (key, source) in manual) dependencies[key] = source;
            SqlDependency.Apply(stack, locks, db, dependencies);
            return new InspectionResult(sources, stack);
        }, token);
    }
}
