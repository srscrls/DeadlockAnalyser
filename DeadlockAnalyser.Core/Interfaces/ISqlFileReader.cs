namespace DeadlockAnalyser.Core.Interfaces;

public interface ISqlFileReader
{
    Task<string> ReadAsync(string path, CancellationToken token);
}
