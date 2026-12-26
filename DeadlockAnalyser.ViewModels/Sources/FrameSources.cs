using DeadlockAnalyser.Core.Caching;
using DeadlockAnalyser.Core.Inspection;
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
                    return SqlSource.FromServer(new(server, cache.DatabaseFor(db), schema, name, cache.Mapping?.TargetId), definition);
            }
            return SqlSource.Captured;
        }).ToArray();

    public static string MatchLabel(StatementMatch match) => match switch
    {
        StatementMatch.Exact => "Exact match",
        StatementMatch.Partial => "Partial match",
        StatementMatch.Unverified => "No verified match",
        _ => "Captured SQL"
    };
}
