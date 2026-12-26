using DeadlockAnalyser.Core.Sources;

namespace DeadlockAnalyser.ViewModels.Sources;

public sealed record SqlSourceTarget(string Label, SqlDependency? Dependency, SqlSource? Source);
