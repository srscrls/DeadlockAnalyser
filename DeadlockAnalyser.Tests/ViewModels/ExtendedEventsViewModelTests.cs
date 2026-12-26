using DeadlockAnalyser.Core.Comparison;
using DeadlockAnalyser.Core.Interfaces;
using DeadlockAnalyser.ViewModels.ExtendedEvents;
using NUnit.Framework;

namespace DeadlockAnalyser.Tests.ViewModels;

public class ExtendedEventsViewModelTests
{
    private sealed class Reader : IExtendedEventsReader
    {
        public TaskCompletionSource<DeadlockImportResult> Pending { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource<CancellationToken> Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public (string Server, bool Ring, int Days, int Limit) Request { get; private set; }

        public Task<DeadlockImportResult> ReadAsync(string server, bool ring, int days, int limit, CancellationToken token)
        {
            Request = (server, ring, days, limit);
            Started.TrySetResult(token);
            return Pending.Task;
        }
    }

    [TestCase("0", "100")]
    [TestCase("366", "100")]
    [TestCase("30", "0")]
    [TestCase("30", "1001")]
    [TestCase("invalid", "5")]
    public async Task InvalidRangeSkipsReader(string days, string limit)
    {
        var reader = new Reader();
        using var model = new ExtendedEventsViewModel(reader) { Days = days, Limit = limit };
        Assert.That(await model.ImportAsync(), Is.False);
        Assert.That(reader.Started.Task.IsCompleted, Is.False);
        Assert.That(model.CanEdit, Is.True);
    }

    [Test]
    public async Task EmptyResultRestoresEditingAndIncludesReaderNotes()
    {
        var reader = new Reader();
        using var model = new ExtendedEventsViewModel(reader);
        Assert.That(model.AutoResolve, Is.True);
        var import = model.ImportAsync();
        Assert.That(model.CanEdit, Is.False);
        Assert.That(await model.ImportAsync(), Is.False);
        reader.Pending.SetResult(new(ComparisonBatch.Build([]), ["No retained events"]));
        Assert.That(await import, Is.False);
        Assert.That(reader.Request, Is.EqualTo(("lpc:localhost", false, 30, 100)));
        Assert.That(model.Status, Does.Contain("No retained events"));
        Assert.That(model.CanEdit, Is.True);
    }

    [Test]
    public async Task ClosingCancelsReadAndDiscardsLateImport()
    {
        var reader = new Reader();
        using var model = new ExtendedEventsViewModel(reader);
        var import = model.ImportAsync();
        var token = await reader.Started.Task.WaitAsync(TimeSpan.FromSeconds(5));
        model.Dispose();
        reader.Pending.SetResult(new(ComparisonBatch.Build([("sample", new([], [], []))]), []));
        Assert.That(await import, Is.False);
        Assert.That(token.IsCancellationRequested, Is.True);
        Assert.That(model.Result, Is.Null);
    }
}
