using DeadlockAnalyser.Core.Resources.Keys;

namespace DeadlockAnalyser.Core.Analysis;

internal static class SqlSuggestions
{
    public const string SerialPlan = "OPTION (MAXDOP 1)";
    public const string UpdateLock = "WITH (UPDLOCK)";

    public static string? CoveringIndexFor(CycleFacts facts, IReadOnlyDictionary<int, KeyCandidate> keys)
    {
        var reader = facts.Read!.Waiter.Participant!;
        var access = facts.Access!;
        var statement = reader.Process.Frames.Select(f => f.Sql).Append(reader.Process.InputBuffer)
            .FirstOrDefault(t => !string.IsNullOrWhiteSpace(t) && t != "unknown") ?? "";
        return CoveringIndex.Suggest(statement, access.Resource, keys.GetValueOrDefault(access.Resource.Number));
    }
}
