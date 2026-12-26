using DeadlockAnalyser.Core.Models;
using DeadlockAnalyser.Core.Overview;

namespace DeadlockAnalyser.Core.Cycles;

public record CycleStep(ResourceDetails Resource, RequestDetails Waiter, RequestDetails Owner);
