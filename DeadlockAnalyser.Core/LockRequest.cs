namespace DeadlockAnalyser.Core;

public record LockRequest(string ProcessId, string? Mode, string? RequestType);
