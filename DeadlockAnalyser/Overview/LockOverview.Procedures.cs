using System.Data.Common;
using System.Windows;
using DeadlockAnalyser.Core.Inspection;
using DeadlockAnalyser.Core.Overview;
using DeadlockAnalyser.Core.Sources;
using DeadlockAnalyser.Sources;

namespace DeadlockAnalyser.Overview;

public partial class LockOverview
{
    private CancellationTokenSource? procedureLookup;

    internal void StopProcedures()
    {
        procedureLookup?.Cancel();
        procedureLookup = null;
        operations.Clear();
        UpdateBadges();
        ProcedureStatus.Text = "";
    }

    internal void RefreshStatements() => StartProcedures(cachedOnly: true);

    private async void StartProcedures(bool cachedOnly = false)
    {
        StopProcedures();
        if (graph == null) return;
        var server = KeyServer.Text.Trim();
        var cache = Cache;
        var rows = LockRow.Build(graph);
        if (rows.Length == 0) return;
        using var operation = new CancellationTokenSource();
        procedureLookup = operation;
        UpdateRefreshButton();
        var token = operation.Token;
        ProcedureStatus.Text = "Reading procedure definitions…";
        using var limit = new SemaphoreSlim(3);
        var reads = new Dictionary<(string, string, string), Task<string>>();
        async Task<string> Read(string db, string schema, string name)
        {
            await limit.WaitAsync(token).ConfigureAwait(false);
            try
            {
                return await Task.Run(() => definitionsReader.ReadAsync(server, cache.DatabaseFor(db), schema, name, token, cache.Mapping?.TargetId), token);
            }
            finally { limit.Release(); }
        }

        async Task<bool> Inspect(LockRow row)
        {
            var worker = row.Worker;
            var frames = FrameSources.Frames(worker);
            var definitions = new string?[frames.Length];
            bool complete = true;
            for (int i = 0; i < frames.Length; i++)
            {
                if (cache.SelectedSource(worker.Process, i) is { } manual)
                {
                    definitions[i] = manual.Definition;
                    if (ProcedureAddress.Named(frames[i]) && manual.Definition == null) complete = false;
                    continue;
                }
                if (!ProcedureAddress.Named(frames[i])) continue;
                var (db, schema, name) = ProcedureAddress.Address(worker, frames[i]);
                try
                {
                    var text = cache.Definition(server, db, schema, name);
                    if (text == null)
                    {
                        if (cachedOnly) { complete = false; continue; }
                        if (!reads.TryGetValue((db, schema, name), out var read))
                            reads[(db, schema, name)] = read = Read(db, schema, name);
                        text = await read;
                        if (token.IsCancellationRequested) return false;
                        cache.Remember(server, db, schema, name, text);
                    }
                    definitions[i] = text;
                }
                catch (Exception ex) when (ex is DbException or InvalidOperationException or ArgumentException
                    or TimeoutException or OperationCanceledException)
                {
                    if (token.IsCancellationRequested) return false;
                    complete = false;
                }
            }
            var locks = row.Held.Concat(row.Requested).ToArray();
            var stack = await Task.Run(() => new StackInspection(frames, definitions, locks, worker.Process.InputBuffer));
            if (token.IsCancellationRequested) return false;
            foreach (var entry in locks)
                RememberStatement(entry, stack.Matches.GetValueOrDefault(entry));
            return complete && stack.Sources.All(s => s.Match != StatementMatch.Unverified);
        }

        bool complete = false;
        try
        {
            var results = await Task.WhenAll(rows.Select(Inspect));
            if (token.IsCancellationRequested) return;
            int named = rows.Count(r => r.Worker.HasProcedure);
            int matched = rows.Where((r,i) => r.Worker.HasProcedure && results[i]).Count();
            complete = matched == named;
            ProcedureStatus.Text = named == 0 || cachedOnly && !complete ? "" :
                $"Procedure matches · {matched}/{named} workers" + (complete ? "" : " · Some frames unavailable");
        }
        finally
        {
            if (procedureLookup == operation)
            {
                procedureLookup = null;
                UpdateRefreshButton();
            }
        }
    }
}
