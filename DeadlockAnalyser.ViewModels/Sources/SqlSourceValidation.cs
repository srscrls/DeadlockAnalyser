using DeadlockAnalyser.Core.Inspection;
using DeadlockAnalyser.Core.Sources;

namespace DeadlockAnalyser.ViewModels.Sources;

public sealed record SqlSourceValidation(string Message, SqlInspection? Preview = null,
    SqlSource? Selection = null, bool Failed = false)
{
    public static SqlSourceValidation Matched(SqlSource source, SqlInspection sql)
    {
        var message = sql.Match == StatementMatch.Unverified
            ? $"{FrameSources.MatchLabel(sql.Match)} · {sql.Status} Applying this source will show unverified SQL."
            : sql.Status;
        return new(message, sql, source);
    }
}
