using DeadlockAnalyser.Core.Models;

namespace DeadlockAnalyser.Core.Overview;

public record ProcessDetails(Participant Process, bool IsVictim)
{
    public string DisplayProcedure => LockRow.ShortName(Procedure);

    public int ProcedureFrameIndex => Array.FindIndex(Process.Frames, f =>
        !string.IsNullOrWhiteSpace(f.Procedure) &&
        !string.Equals(f.Procedure, "unknown", StringComparison.OrdinalIgnoreCase) &&
        !string.Equals(f.Procedure, "adhoc", StringComparison.OrdinalIgnoreCase));
    public bool HasProcedure => ProcedureFrameIndex >= 0;
    public string Procedure => HasProcedure ? Process.Frames[ProcedureFrameIndex].Procedure! : "SQL batch";
    public string Preview
    {
        get
        {
            var sql = Process.Frames.Select(f => f.Sql).Append(Process.InputBuffer)
                .FirstOrDefault(s => !string.IsNullOrWhiteSpace(s) && s != "unknown");
            return sql == null ? "SQL unavailable" : string.Join(" ", sql.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        }
    }
    public string Role => IsVictim ? "Victim" : "";
    public string? Database => Process.Attributes.GetValueOrDefault("currentdbname")
        ?? Process.Attributes.GetValueOrDefault("currentdb");
    public string? Wait => Process.Attributes.GetValueOrDefault("waitresource");
    public string? WaitTime => Process.Attributes.GetValueOrDefault("waittime");
    public string Sql => string.Join("\n\n", Process.Frames.Select((f, i) =>
        $"-- Frame {i + 1}   {f.Procedure ?? "(ad hoc)"}   Line {f.Line ?? "?"}\n{f.Sql}")
        .Append("-- Input buffer\n" + (Process.InputBuffer ?? "(not supplied)")));
}
