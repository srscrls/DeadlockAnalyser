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
        using var operation = new CancellationTokenSource();
        procedureLookup = operation;
        UpdateRefreshButton();
        var token = operation.Token;
        ProcedureStatus.Text = "Reading procedure definitions…";
        try
        {
            var status = await procedures.InspectAsync(graph, cache, server, cachedOnly, RememberStatement, token);
            if (procedureLookup == operation) ProcedureStatus.Text = status;
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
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
