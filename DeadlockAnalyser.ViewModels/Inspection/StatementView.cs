using DeadlockAnalyser.Core.Inspection;
using DeadlockAnalyser.Core.Overview;

namespace DeadlockAnalyser.ViewModels.Inspection;

public sealed record StatementView(SqlInspection Sql, LockEntry[] Requests, int Focus)
{
    public static StatementView ForDependency(SqlInspection dependency, LockEntry entry)
    {
        var sql = SqlExcerpt.Slice(dependency, dependency.Start, dependency.End);
        var hit = sql.Hits.FirstOrDefault(h => h.Entry == entry);
        return new(sql, [entry], hit?.Offset ?? 0);
    }

    public static StatementView ForFrame(StackInspection stack, int index, LockEntry? owner, LockEntry? wait, bool excerpt)
    {
        var source = stack.Sources[index];

        bool Mapped(LockEntry? entry) => entry != null && stack.Matches.TryGetValue(entry, out var m) && m.FrameIndex == index;
        var acquisitions = source.Acquisitions.Where(a => a.Entry == owner).ToArray();
        var requests = new[] { owner, wait }.OfType<LockEntry>().Where(e => e.Pending && Mapped(e)).ToArray();
        bool requested = requests.Length > 0;
        var sql = source with
        {
            Acquisitions = acquisitions,
            Hits = source.Hits.Where(h => h.Entry == owner || h.Entry == wait).ToArray(),
            Start = requested ? source.Start : -1, End = requested ? source.End : -1
        };
        int focus = requested ? sql.Start : acquisitions.FirstOrDefault()?.Start ?? -1;
        if (excerpt && focus >= 0)
        {
            sql = SqlExcerpt.Slice(sql, focus, requested ? sql.End : acquisitions[0].End);
            focus = 0;
        }
        return new(sql, requests, focus);
    }
}
