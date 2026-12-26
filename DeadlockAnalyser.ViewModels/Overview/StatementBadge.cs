using DeadlockAnalyser.Core.Inspection;
using System.Text.RegularExpressions;

namespace DeadlockAnalyser.ViewModels.Overview;

public sealed record StatementBadge(string Label, string Preview, string Sql)
{
    internal static StatementBadge From(StatementLock match) =>
        new(match.Operation + (match.Inferred ? " · likely" : ""),
            Regex.Replace(match.Sql.Trim(), @"\s+", " "), match.Sql);
}
