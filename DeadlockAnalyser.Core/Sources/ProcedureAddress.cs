using DeadlockAnalyser.Core.Models;
using DeadlockAnalyser.Core.Overview;

namespace DeadlockAnalyser.Core.Sources;

public static class ProcedureAddress
{
    public static bool Named(Frame frame) =>
        !string.IsNullOrWhiteSpace(frame.Procedure) &&
        !string.Equals(frame.Procedure, "adhoc", StringComparison.OrdinalIgnoreCase) &&
        !string.Equals(frame.Procedure, "unknown", StringComparison.OrdinalIgnoreCase);

    public static (string Database, string Schema, string Name) Address(ProcessDetails worker, Frame frame)
    {
        var parts = (frame.Procedure ?? "").Split('.').Select(p => p.Trim('[',']','"')).Reverse().ToArray();
        var db = parts.ElementAtOrDefault(2);
        if (db == null || Guid.TryParse(db, out _)) db = worker.Process.Attributes.GetValueOrDefault("currentdbname");
        return (db ?? "", parts.ElementAtOrDefault(1) ?? "dbo", parts[0]);
    }
}
