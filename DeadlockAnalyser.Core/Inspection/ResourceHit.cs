using DeadlockAnalyser.Core.Overview;

namespace DeadlockAnalyser.Core.Inspection;

public record ResourceHit(LockEntry Entry, int Offset, int Length, bool Tentative = false);
