namespace DeadlockAnalyser.Core;

public record CycleStep(ResourceDetails Resource, RequestDetails Waiter, RequestDetails Owner);
