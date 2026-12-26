using System.ComponentModel;
using System.Data.Common;
using System.Runtime.CompilerServices;

namespace DeadlockAnalyser.ViewModels.Shared;

// These dialogs allow one query at a time. Closing discards even a successful late result.
public abstract class SqlDialogViewModel : INotifyPropertyChanged, IDisposable
{
    private CancellationTokenSource? pending;
    private bool closed;

    public event PropertyChangedEventHandler? PropertyChanged;
    protected void Notify([CallerMemberName] string? name = null) =>
        PropertyChanged?.Invoke(this, new(name));

    public bool CanEdit => !closed && pending == null;
    public string Status
    {
        get;
        protected set { field = value; Notify(); }
    } = "";

    protected async Task RunAsync<T>(string message, Func<CancellationToken, Task<T>> read, Action<T> publish)
    {
        if (!CanEdit) return;
        using var operation = new CancellationTokenSource();
        pending = operation;
        Notify(nameof(CanEdit));
        Status = message;
        try
        {
            var result = await read(operation.Token);
            if (!closed) publish(result);
        }
        catch (OperationCanceledException) when (closed) { }
        catch (Exception ex) when (ex is DbException or InvalidOperationException or ArgumentException
            or TimeoutException or OperationCanceledException)
        {
            if (!closed) Status = ex.Message;
        }
        finally
        {
            pending = null;
            Notify(nameof(CanEdit));
        }
    }

    public void Dispose()
    {
        if (closed) return;
        closed = true;
        pending?.Cancel();
        Notify(nameof(CanEdit));
        GC.SuppressFinalize(this);
    }
}
