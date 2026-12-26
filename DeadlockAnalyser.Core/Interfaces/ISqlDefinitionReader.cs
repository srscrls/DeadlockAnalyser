namespace DeadlockAnalyser.Core.Interfaces;

public interface ISqlDefinitionReader
{
    Task<string> ReadAsync(string server, string database, string schema, string name, CancellationToken token, int? expectedId = null);
}
