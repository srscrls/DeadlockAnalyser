using DeadlockAnalyser.Core.Caching;
using DeadlockAnalyser.Core.Interfaces;
using DeadlockAnalyser.Core.Models;
using DeadlockAnalyser.Core.Resources;

namespace DeadlockAnalyser.ViewModels.Overview;

public sealed class KeyLookup(IKeyRecordReader reader)
{
    public async Task<List<string>> ResolveAsync(DeadlockGraph source, ResolutionCache cache, string server,
        bool automatic, Action<string> progress, CancellationToken token)
    {
        var failures = new List<string>();
        if (automatic)
        {
            progress("Preparing current key lookup…");
            await Task.Delay(400, token);
        }
        for (int i = 0; i < source.Resources.Length; i++)
        {
            var resource = source.Resources[i];
            if (resource.Type != "keylock" || cache.Keys(source, server).ContainsKey(i + 1)) continue;
            token.ThrowIfCancellationRequested();
            var target = ResourceLocator.From(source, resource);
            progress($"Resolving R{i + 1} on {target.Database}…");
            try
            {
                var result = await reader.ReadAsync(server, target.Database ?? "", source,
                    target, false, token, cache.Mapping);
                token.ThrowIfCancellationRequested();
                if (result.Key != null)
                {
                    cache.RememberKey(source, server, i + 1, result.Key);
                }
                else failures.Add($"R{i + 1} · {result.Report}");
            }
            catch (Exception ex) when (ex is System.Data.Common.DbException or ArgumentException or InvalidOperationException or TimeoutException)
            {
                failures.Add($"R{i + 1} · {ex.Message}");
            }
        }
        token.ThrowIfCancellationRequested();
        return failures;
    }
}
