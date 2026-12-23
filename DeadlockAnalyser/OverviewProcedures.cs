using DeadlockAnalyser.Core;
using Microsoft.Data.SqlClient;
using System.Windows;

namespace DeadlockAnalyser;

public partial class LockOverview
{
    private CancellationTokenSource? procedureLookup;
    private readonly Dictionary<string, Task<bool>> pendingProcedures = [];

    internal void StopProcedures()
    {
        procedureLookup?.Cancel();
        procedureLookup = null;
        pendingProcedures.Clear();
        explanations.Clear();
        operations.Clear();
        UpdateBadges();
        ProcedureStatus.Text = "";
        LoadProcedures.IsEnabled = true;
    }

    private void ReloadProcedures(object sender, RoutedEventArgs e) => StartProcedures(retry: true);

    private async void StartProcedures(bool cachedOnly = false, bool retry = false)
    {
        StopProcedures();
        if (graph == null) return;
        var server = KeyServer.Text.Trim();
        var rows = LockRow.Build(graph).Where(r => r.Worker.Process.Frames.Length > 0).ToArray();
        if (rows.Length == 0) return;
        using var operation = new CancellationTokenSource();
        procedureLookup = operation;
        UpdateRefreshButton();
        var token = operation.Token;
        LoadProcedures.IsEnabled = false;
        ProcedureStatus.Text = "Reading procedure definitions…";
        using var limit = new SemaphoreSlim(3);
        var reads = new Dictionary<(string, string, string), Task<string>>();
        async Task<string> Read(string db, string schema, string name)
        {
            await limit.WaitAsync(token).ConfigureAwait(false);
            try
            {
                return await Task.Run(() => ProcedureReader.ReadAsync(server, db, schema, name, token), token);
            }
            finally { limit.Release(); }
        }

        async Task<bool> Inspect(LockRow row)
        {
            var worker = row.Worker;
            var frames = worker.Process.Frames;
            var definitions = new string?[frames.Length];
            bool complete = true;
            for (int i = 0; i < frames.Length; i++)
            {
                if (!ProcedureReader.Named(frames[i])) continue;
                var (db, schema, name) = ProcedureReader.Address(worker, frames[i]);
                try
                {
                    var text = retry ? null : Cache.Definition(server, db, schema, name);
                    if (text == null)
                    {
                        if (cachedOnly) { complete = false; continue; }
                        if (!reads.TryGetValue((db, schema, name), out var read))
                            reads[(db, schema, name)] = read = Read(db, schema, name);
                        text = await read;
                        if (token.IsCancellationRequested) return false;
                        Cache.Remember(server, db, schema, name, text);
                    }
                    definitions[i] = text;
                }
                catch (Exception ex) when (ex is SqlException or InvalidOperationException or ArgumentException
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
                RememberExplanation(entry, stack.Explain(entry), stack.Matches.GetValueOrDefault(entry));
            return complete && stack.Sources.All(s => s.Match != StatementMatch.Unverified);
        }

        bool complete = false;
        try
        {
            foreach (var row in rows) pendingProcedures[row.Worker.Process.Id] = Inspect(row);
            var results = await Task.WhenAll(pendingProcedures.Values);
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
                pendingProcedures.Clear();
                LoadProcedures.IsEnabled = !complete;
            }
        }
    }
}
