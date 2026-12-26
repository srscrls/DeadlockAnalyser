using DeadlockAnalyser.Core.Inspection;
using DeadlockAnalyser.Core.Sources;

namespace DeadlockAnalyser.ViewModels.Inspection;

// Keep labels and SQL from the same source selection, even if a later request changes the cache.
public sealed record InspectionResult(SqlSource[] Sources, StackInspection Stack);
