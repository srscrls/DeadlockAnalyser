using DeadlockAnalyser.Core.Sql;
using DeadlockAnalyser.Core.Models;

namespace DeadlockAnalyser.Core.Overview;

public record RequestDetails(LockRequest Request, string Role, ProcessDetails? Participant, string? Activity)
{
    public bool CanInspect => Participant != null;
    public string ProcedureLabel => Participant is { HasProcedure: true } p
        ? SqlObjectName.ShortLabel(p.DisplayProcedure)
        : Participant?.Preview ?? "Unknown process";
    public string ProcessLabel => Participant is null ? Request.ProcessId + " (unresolved)" : Request.ProcessId;
}
