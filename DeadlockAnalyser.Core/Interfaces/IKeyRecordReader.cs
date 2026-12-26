using DeadlockAnalyser.Core.Models;
using DeadlockAnalyser.Core.Resources.Keys;
using DeadlockAnalyser.Core.Resources;

namespace DeadlockAnalyser.Core.Interfaces;

public interface IKeyRecordReader
{
    Task<(KeyCandidate? Key, string Report, Dictionary<string, string> Columns)> ReadAsync(string server, string database,
        DeadlockGraph graph, ResourceLocator target, bool fullRow, CancellationToken token, DatabaseMapping? mapping = null);
}
