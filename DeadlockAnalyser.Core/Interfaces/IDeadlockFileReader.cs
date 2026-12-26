using DeadlockAnalyser.Core.Comparison;

namespace DeadlockAnalyser.Core.Interfaces;

public interface IDeadlockFileReader
{
    Task<DeadlockImportResult> ReadAsync(string[] paths, CancellationToken token);
}
