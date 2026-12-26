namespace DeadlockAnalyser.ViewModels.Shared;

// One instance per independent activity. Start, cancel and finish on the owning UI context.
// Only the token is passed to background work.
public sealed class AsyncOperation
{
    private Run? current;
    public bool IsRunning => current != null;

    public Run Start()
    {
        var previous = current;
        var next = new Run(this);
        current = next;
        previous?.Cancel();
        return next;
    }

    // User cancellation keeps ownership so the caller can report partial progress.
    public void Cancel() => current?.Cancel();

    // A new selection or a closed window must not receive even a cancellation message.
    public void Discard()
    {
        var previous = current;
        current = null;
        previous?.Cancel();
    }

    public sealed class Run : IDisposable
    {
        private readonly AsyncOperation owner;
        private readonly CancellationTokenSource source = new();

        internal Run(AsyncOperation owner)
        {
            this.owner = owner;
            Token = source.Token;
        }

        public CancellationToken Token { get; }
        public bool IsCurrent => owner.current == this;
        public bool CanPublish => IsCurrent && !Token.IsCancellationRequested;

        internal void Cancel() => source.Cancel();

        // Clear busy state before notifying observers. A stale run cannot finish its successor.
        public bool Finish()
        {
            if (!IsCurrent) return false;
            owner.current = null;
            return true;
        }

        public void Dispose()
        {
            Finish();
            source.Dispose();
        }
    }
}
