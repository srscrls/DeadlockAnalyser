namespace DeadlockAnalyser.Core;

public record RequestDetails(LockRequest Request, string Role, ProcessDetails? Participant, string? Activity)
{
    public string ProcessLabel => Participant is null ? Request.ProcessId + " (unresolved)" : Request.ProcessId;
}
