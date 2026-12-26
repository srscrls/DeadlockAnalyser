using DeadlockAnalyser.Core.Sources;

namespace DeadlockAnalyser.Core.Interfaces;

public interface ISqlDependencyReader
{
    Task<Dictionary<string, SqlSource>> DependenciesAsync(
        string server, string database, string schema, string name, CancellationToken token, int? expectedId = null, string? captured = null);
}
