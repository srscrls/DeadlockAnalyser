using DeadlockAnalyser.Core.Interfaces;

namespace DeadlockAnalyser.Infrastructure.FileSystem;

public sealed class SqlFileReader : ISqlFileReader
{
    public Task<string> ReadAsync(string path, CancellationToken token) =>
        File.ReadAllTextAsync(path, token);
}
