namespace DeadlockAnalyser.Core.Models;

public record LockRequest(string ProcessId, string? Mode, string? RequestType);
