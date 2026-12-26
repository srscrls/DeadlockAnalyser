using DeadlockAnalyser.Core.Comparison;

namespace DeadlockAnalyser.Core.Interfaces;

public interface IExtendedEventsReader
{
    Task<DeadlockImportResult> ReadAsync(string server, bool ring, int days, int limit, CancellationToken token);
}
