using DeadlockAnalyser.Core.Resources;

namespace DeadlockAnalyser.Core.Interfaces;

public interface IDatabaseMappingValidator
{
    Task<DatabaseMapping> ValidateAsync(string server, string target, ResourceLocator[] resources, CancellationToken token);
}
