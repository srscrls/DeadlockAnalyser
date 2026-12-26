using DeadlockAnalyser.ViewModels.Shared;
using NUnit.Framework;

namespace DeadlockAnalyser.Tests.ViewModels;

public class AsyncOperationTests
{
    [Test]
    public void ReplacingDetachesBeforeCallingCancellationHandlers()
    {
        var operations = new AsyncOperation();
        using var first = operations.Start();
        bool? finished = null;
        using var registration = first.Token.Register(() => finished = first.Finish());
        using var second = operations.Start();
        Assert.That(finished, Is.False);
        Assert.That(first.CanPublish, Is.False);
        Assert.That(second.CanPublish, Is.True);
        Assert.That(operations.IsRunning, Is.True);
        Assert.That(second.Finish(), Is.True);
        Assert.That(operations.IsRunning, Is.False);
    }

    [Test]
    public void CancellationAllowsFinalStatusButDiscardDropsOwnership()
    {
        var operations = new AsyncOperation();
        using var run = operations.Start();
        operations.Cancel();
        Assert.That(run.Token.IsCancellationRequested, Is.True);
        Assert.That(run.CanPublish, Is.False);
        Assert.That(run.IsCurrent, Is.True);
        operations.Discard();
        Assert.That(run.IsCurrent, Is.False);
        Assert.That(operations.IsRunning, Is.False);
    }

    [Test]
    public void DisposalOfSupersededWorkCannotClearReplacement()
    {
        var operations = new AsyncOperation();
        var first = operations.Start();
        using (var second = operations.Start())
        {
            first.Dispose();
            Assert.That(second.CanPublish, Is.True);
        }
        Assert.That(operations.IsRunning, Is.False);
    }
}
