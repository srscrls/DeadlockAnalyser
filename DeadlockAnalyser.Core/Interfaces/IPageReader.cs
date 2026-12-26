using DeadlockAnalyser.Core.Resources.Pages;
using DeadlockAnalyser.Core.Resources;

namespace DeadlockAnalyser.Core.Interfaces;

public interface IPageReader
{
    Task<(string Info, List<PageField> Fields)> ReadAsync(
        string server, ResourceLocator target, CancellationToken token);
}
