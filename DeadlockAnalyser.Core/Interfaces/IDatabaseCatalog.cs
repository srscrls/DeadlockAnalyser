namespace DeadlockAnalyser.Core.Interfaces;

public interface IDatabaseCatalog
{
    Task<IReadOnlyList<string>> ListAsync(string server, CancellationToken token);
}
