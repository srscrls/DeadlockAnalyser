using DeadlockAnalyser.Core.Caching;
using DeadlockAnalyser.Core.Models;
using DeadlockAnalyser.Core.Overview;
using DeadlockAnalyser.Core.Resources.Keys;
using DeadlockAnalyser.Core.Sources;

namespace DeadlockAnalyser.ViewModels.Overview;

// Owned by one Overview. Only the current operation in each slot may publish results.
public sealed class OverviewResolutionViewModel(KeyLookup keys, ProcedureLookup procedures)
{
    private const string Hint = "Current keys only · use the original server";
    private GraphDetails? graph;
    private DeadlockGraph? capture;
    private ResolutionCache cache = new();
    private string server = "";
    private CancellationTokenSource? keyRead;
    private CancellationTokenSource? statementRead;
    private readonly Dictionary<(string, int, string, string), StatementBadge> badges = [];
    private int total;

    public IReadOnlyDictionary<int, KeyCandidate> Values { get; private set; } = new Dictionary<int, KeyCandidate>();
    public string KeyStatus { get; private set; } = Hint;
    public string? KeyDetails { get; private set; }
    public string ProcedureStatus { get; private set; } = "";
    public bool ReadingKeys => keyRead != null;
    public bool Busy => ReadingKeys || statementRead != null;
    public bool CanRefresh => !Busy && capture != null && graph != null && server.Length > 0;
    public bool CanResolve => ReadingKeys || Values.Count < total;
    public bool HasKeys => total > 0;

    public event Action? Changed;
    public event Action? KeysChanged;
    public event Action? StatementsChanged;

    private static (string, int, string, string) CardKey(LockEntry entry) =>
        (entry.Link.Request.ProcessId, entry.Number, entry.Link.Role, entry.Mode);

    public StatementBadge? Badge(LockEntry entry) => badges.GetValueOrDefault(CardKey(entry));

    public void Select(GraphDetails? details, DeadlockGraph? source, ResolutionCache target, string address)
    {
        Stop();
        graph = details;
        capture = source;
        cache = target;
        server = address.Trim();
        total = source?.Resources.Count(r => r.Type == "keylock") ?? 0;
        ReadCachedKeys();
        KeyStatus = Values.Count == 0 ? Hint : Summary("cached");
        KeyDetails = null;
        Changed?.Invoke();
    }

    public void Stop()
    {
        // Detach before cancelling. A reader may complete inline during Cancel().
        var previous = keyRead;
        keyRead = null;
        previous?.Cancel();
        StopStatements();
    }

    private void StopStatements()
    {
        var previous = statementRead;
        statementRead = null;
        previous?.Cancel();
        badges.Clear();
        ProcedureStatus = "";
        StatementsChanged?.Invoke();
        Changed?.Invoke();
    }

    public Task LoadAsync(bool automatic) => Task.WhenAll(
        InspectAsync(cachedOnly: !automatic),
        automatic && CanResolve && !ReadingKeys ? ResolveAsync(automatic: true) : Task.CompletedTask);

    public Task RefreshAsync()
    {
        if (!CanRefresh || capture == null || graph == null) return Task.CompletedTask;
        var addresses = graph.Processes.SelectMany(p => p.Process.Frames.Where(ProcedureAddress.Named)
            .Select(f => ProcedureAddress.Address(p, f)));
        cache.Invalidate(capture, server, addresses);
        Select(graph, capture, cache, server);
        KeysChanged?.Invoke();
        return Task.WhenAll(InspectAsync(cachedOnly: false), HasKeys ? ResolveAsync() : Task.CompletedTask);
    }

    public async Task InspectAsync(bool cachedOnly = true)
    {
        StopStatements();
        if (graph == null) return;
        using var operation = new CancellationTokenSource();
        statementRead = operation;
        ProcedureStatus = "Reading procedure definitions…";
        Changed?.Invoke();
        try
        {
            var status = await procedures.InspectAsync(graph, cache, server, cachedOnly, (entry, match) =>
            {
                if (statementRead == operation && match != null)
                    badges[CardKey(entry)] = StatementBadge.From(match);
            }, operation.Token);
            if (statementRead == operation) ProcedureStatus = status;
        }
        catch (OperationCanceledException) when (operation.IsCancellationRequested) { }
        catch (Exception ex)
        {
            if (statementRead == operation) ProcedureStatus = $"Procedure inspection failed · {ex.Message}";
        }
        finally
        {
            if (statementRead == operation)
            {
                statementRead = null;
                StatementsChanged?.Invoke();
                Changed?.Invoke();
            }
        }
    }

    private string Summary(string kind) =>
        $"{Values.Count} of {total} {kind} key candidates · historical values may differ";

    private void ReadCachedKeys()
    {
        // Publish a snapshot so other tabs never see a partially updated dictionary.
        Values = capture == null || !HasKeys ? new Dictionary<int, KeyCandidate>() :
            new Dictionary<int, KeyCandidate>(cache.Keys(capture, server));
    }

    public void RememberRecordKey(int number, KeyCandidate value)
    {
        if (capture == null || Values.ContainsKey(number)) return;
        cache.RememberKey(capture, server, number, value);
        ReadCachedKeys();
        if (!ReadingKeys)
        {
            KeyStatus = Summary("current");
            KeyDetails = null;
        }
        KeysChanged?.Invoke();
        Changed?.Invoke();
    }

    public void CancelKeys() => keyRead?.Cancel();

    public async Task ResolveAsync(bool automatic = false)
    {
        if (ReadingKeys || capture == null || !CanResolve) return;
        KeyDetails = null;
        if (server.Length == 0)
        {
            KeyStatus = "Enter the original server.";
            Changed?.Invoke();
            return;
        }
        using var operation = new CancellationTokenSource();
        keyRead = operation;
        Changed?.Invoke();
        try
        {
            var failures = await keys.ResolveAsync(capture, cache, server, automatic, message =>
            {
                if (keyRead != operation) return;
                KeyStatus = message;
                Changed?.Invoke();
            }, operation.Token);
            if (keyRead != operation) return;
            ReadCachedKeys();
            KeyStatus = failures.Count == 0 ? Summary("current") :
                $"{Values.Count} of {total} current key candidates · hover for skipped resources";
            if (failures.Count > 0) KeyDetails = string.Join("\n", failures);
        }
        catch (Exception ex)
        {
            if (keyRead != operation) return;
            ReadCachedKeys();
            KeyStatus = operation.IsCancellationRequested ? "Lookup cancelled." : $"Key lookup failed · {ex.Message}";
        }
        finally
        {
            if (keyRead == operation)
            {
                keyRead = null;
                KeysChanged?.Invoke();
                Changed?.Invoke();
            }
        }
    }
}
