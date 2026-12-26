using DeadlockAnalyser.Core.Caching;
using DeadlockAnalyser.Core.Inspection;
using DeadlockAnalyser.Core.Interfaces;
using DeadlockAnalyser.Core.Models;
using DeadlockAnalyser.Core.Overview;
using DeadlockAnalyser.Core.Sources;

namespace DeadlockAnalyser.ViewModels.Sources;

public static class FrameSources
{
    public static Frame[] Frames(ProcessDetails worker) =>
        [.. worker.Process.Frames, new Frame(null, null, worker.Process.InputBuffer ?? "")];

    public static string Name(ProcessDetails worker, int index) =>
        index < worker.Process.Frames.Length
            ? LockRow.ShortName(worker.Process.Frames[index].Procedure ?? "Ad hoc")
            : "Input buffer";

    public static SqlSource[] Resolve(ResolutionCache cache, ProcessDetails worker, string server) =>
        Frames(worker).Select((frame, index) =>
        {
            if (cache.SelectedSource(worker.Process, index) is { } selected) return selected;
            if (ProcedureAddress.Named(frame))
            {
                var (db, schema, name) = ProcedureAddress.Address(worker, frame);
                if (cache.Definition(server, db, schema, name) is { } definition)
                    return new SqlSource("SQL Server", definition, $"{server} / {cache.DatabaseFor(db)}.{schema}.{name}");
            }
            return SqlSource.Captured;
        }).ToArray();

    public static Task<StackInspection> InspectAsync(ISqlDependencyReader dependencyReader, ResolutionCache cache, LockRow row,
        string server, SqlSource[] sources, CancellationToken token)
    {
        var process = row.Worker.Process;
        var frames = Frames(row.Worker);

        var definitions = sources.Select(s => s.Definition).ToArray();
        var locks = row.Held.Concat(row.Requested).ToArray();
        var (db, schema, name) = ProcedureAddress.Address(row.Worker, frames[0]);

        var manual = cache.Dependencies(process).ToArray();
        return Task.Run(async () =>
        {
            var stack = new StackInspection(frames, definitions, locks, process.InputBuffer);
            Dictionary<string, SqlSource> dependencies = new(StringComparer.OrdinalIgnoreCase);
            try
            {
                if (sources[0].Kind == "SQL Server" && sources[0].Detail == $"{server} / {cache.DatabaseFor(db)}.{schema}.{name}" &&
                    locks.Any(e => e.Pending && !e.Exchange && !stack.Matches.ContainsKey(e)))
                    dependencies = await dependencyReader.DependenciesAsync(server, cache.DatabaseFor(db), schema, name, token, cache.Mapping?.TargetId, db);
            }
            catch (Exception ex) when (ex is System.Data.Common.DbException or InvalidOperationException or OperationCanceledException)
            {
                stack.Sources[0] = stack.Sources[0] with { Status = stack.Sources[0].Status + " Dependency metadata unavailable." };
            }
            foreach (var (key, source) in manual) dependencies[key] = source;
            SqlDependency.Apply(stack, locks, db, dependencies);
            return stack;
        });
    }

    public static string MatchLabel(StatementMatch match) => match switch
    {
        StatementMatch.Exact => "Exact match",
        StatementMatch.Partial => "Partial match",
        StatementMatch.Unverified => "No verified match",
        _ => "Captured SQL"
    };
}
