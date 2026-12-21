namespace DeadlockAnalyser.Core;

public record ResourceHit(LockEntry Entry, int Offset, int Length, bool Tentative = false);
