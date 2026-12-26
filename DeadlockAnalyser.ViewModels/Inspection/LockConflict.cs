namespace DeadlockAnalyser.ViewModels.Inspection;

public sealed record LockConflict(bool Pending, string Summary, string Owner, string HeldMode,
    string Waiter, string RequestedMode);
