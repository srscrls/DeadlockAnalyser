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
        ProcedureStatus.Text = "";
        LoadProcedures.IsEnabled = true;
    }

    private void ReloadProcedures(object sender, RoutedEventArgs e) => StartProcedures(retry: true);

    private async void StartProcedures(bool cachedOnly = false, bool retry = false)
    {
        StopProcedures();
        if (graph == null) return;
        var server = KeyServer.Text.Trim();
        var rows = LockRow.Build(graph).Where(r => r.Worker.HasProcedure).ToArray();
        if (rows.Length == 0) return;
        if (cachedOnly && !rows.Any(r =>
        {
            var (db, schema, name) = ProcedureReader.Address(r.Worker);
            return Cache.Definition(server, db, schema, name) != null;
        })) return;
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
            var frame = worker.Process.Frames[worker.ProcedureFrameIndex];
            var (db, schema, name) = ProcedureReader.Address(worker);
            try
            {
                var text = retry ? null : Cache.Definition(server, db, schema, name);
                if (text == null)
                {
                    if (cachedOnly) return false;
                    if (!reads.TryGetValue((db, schema, name), out var read))
                        reads[(db, schema, name)] = read = Read(db, schema, name);
                    text = await read;
                    token.ThrowIfCancellationRequested();
                    Cache.Remember(server, db, schema, name, text);
                }
                var locks = row.Held.Concat(row.Requested).ToArray();
                var result = await Task.Run(() => SqlInspection.Create(frame, text, locks), token);
                if (token.IsCancellationRequested || result.Match == StatementMatch.Unverified) return false;
                foreach (var entry in locks) RememberExplanation(entry, result.TooltipExplanation(entry));
                return true;
            }
            catch (Exception ex) when (ex is SqlException or InvalidOperationException or ArgumentException
                or TimeoutException or OperationCanceledException)
            {
                return false;
            }
        }

        bool complete = false;
        try
        {
            foreach (var row in rows) pendingProcedures[row.Worker.Process.Id] = Inspect(row);
            var results = await Task.WhenAll(pendingProcedures.Values);
            if (token.IsCancellationRequested) return;
            int matched = results.Count(ok => ok);
            complete = matched == rows.Length;
            ProcedureStatus.Text = $"Procedure matches · {matched}/{rows.Length} workers" +
                (matched < rows.Length ? " · Using captured SQL for the rest" : "");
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
