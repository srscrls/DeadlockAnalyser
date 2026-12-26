using DeadlockAnalyser.Core.Interfaces;
using DeadlockAnalyser.Core.Models;
using DeadlockAnalyser.Core.Resources;
using DeadlockAnalyser.ViewModels.Restore;
using NUnit.Framework;

namespace DeadlockAnalyser.Tests.ViewModels;

public class RestoreDatabaseViewModelTests
{
    private sealed class Database : IDatabaseCatalog, IDatabaseMappingValidator
    {
        public TaskCompletionSource<DatabaseMapping> Result { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public CancellationToken Token { get; private set; }

        public Task<IReadOnlyList<string>> ListAsync(string server, CancellationToken token) =>
            Task.FromResult<IReadOnlyList<string>>(["Copy"]);

        public Task<DatabaseMapping> ValidateAsync(string server, string target, ResourceLocator[] resources, CancellationToken token)
        {
            Token = token;
            return Result.Task;
        }
    }

    private static readonly DatabaseMapping Mapping = new("Db", 5, "local", "Copy", 8);
    private static readonly DeadlockGraph Graph = new([], [], [
        new Resource("keylock", "r", "Db.dbo.Orders", "PK", [], [])
        { Attributes = new Dictionary<string, string> { ["dbid"] = "5", ["hobtid"] = "32" } }]);

    [Test]
    public async Task ChangingServerClearsCatalogAndPreviousDestination()
    {
        var db = new Database();
        using var model = new RestoreDatabaseViewModel(db, db, Graph, "local", Mapping);
        await model.ListAsync();
        Assert.That(model.Databases, Has.Count.EqualTo(1));
        Assert.That(model.Destination, Is.EqualTo("Copy"));
        model.Server = "other";
        Assert.That(model.Databases, Is.Empty);
        Assert.That(model.Destination, Is.Empty);
        Assert.That(await model.ApplyAsync(), Is.False);
        Assert.That(db.Token.CanBeCanceled, Is.False);
    }

    [Test]
    public async Task UnidentifiedDatabaseCannotBeMapped()
    {
        var db = new Database();
        using var model = new RestoreDatabaseViewModel(db, db, new([], [], []), "local", null);
        Assert.That(model.CanMap, Is.False);
        await model.ListAsync();
        Assert.That(model.Databases, Is.Empty);
        Assert.That(await model.ApplyAsync(), Is.False);
    }

    [Test]
    public async Task ClosingDiscardsLateMapping()
    {
        var db = new Database();
        using var model = new RestoreDatabaseViewModel(db, db, Graph, "local", Mapping);
        var apply = model.ApplyAsync();
        Assert.That(model.CanEdit, Is.False);
        model.Dispose();
        db.Result.SetResult(Mapping);
        Assert.That(await apply, Is.False);
        Assert.That(db.Token.IsCancellationRequested, Is.True);
        Assert.That(model.Mapping, Is.Null);
    }

    [Test]
    public async Task FailedVerificationAllowsCorrection()
    {
        var db = new Database();
        using var model = new RestoreDatabaseViewModel(db, db, Graph, "local", Mapping);
        db.Result.SetException(new InvalidOperationException("Wrong database"));
        Assert.That(await model.ApplyAsync(), Is.False);
        Assert.That(model.Status, Is.EqualTo("Wrong database"));
        Assert.That(model.CanEdit, Is.True);
        model.Destination = "other";
        Assert.That(model.Status, Is.Empty);
    }
}
