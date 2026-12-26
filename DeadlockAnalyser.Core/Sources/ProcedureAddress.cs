using DeadlockAnalyser.Core.Sql;
using DeadlockAnalyser.Core.Models;
using DeadlockAnalyser.Core.Overview;

namespace DeadlockAnalyser.Core.Sources;

public static class ProcedureAddress
{
    public static bool Named(Frame frame) =>
        !string.IsNullOrWhiteSpace(frame.Procedure) &&
        !string.Equals(frame.Procedure, "adhoc", StringComparison.OrdinalIgnoreCase) &&
        !string.Equals(frame.Procedure, "unknown", StringComparison.OrdinalIgnoreCase) &&
        SqlObjectNameParser.Parse(frame.Procedure) != null;

    public static (string Database, string Schema, string Name) Address(ProcessDetails worker, Frame frame)
    {
        var id = SqlObjectNameParser.Parse(frame.Procedure);
        var db = id?.Database;
        if (db == null || Guid.TryParse(db, out _)) db = worker.Process.Attributes.GetValueOrDefault("currentdbname");
        return (db ?? "", id?.Schema ?? "dbo", id?.Name ?? "");
    }
}
