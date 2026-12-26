using DeadlockAnalyser.Core.Interfaces;
using DeadlockAnalyser.Core.Models;
using DeadlockAnalyser.Core.Overview;
using DeadlockAnalyser.Core.Resources;
using DeadlockAnalyser.Core.Sources;
using DeadlockAnalyser.ViewModels.Sources;
using NUnit.Framework;

namespace DeadlockAnalyser.Tests.ViewModels;

public class SqlSourceViewModelTests
{
    private const string Sql = "SELECT Id FROM dbo.Stamp";

    private sealed class Reader : ISqlDefinitionReader, ISqlFileReader
    {
        public int? ExpectedId { get; private set; }
        public Task<string> Result { get; set; } = Task.FromResult(Sql);

        public Task<string> ReadAsync(string path, CancellationToken token) => Result;

        public Task<string> ReadAsync(string server, string database, string schema, string name,
            CancellationToken token, int? expectedId = null)
        {
            ExpectedId = expectedId;
            return Result;
        }
    }

    private static SqlSourceViewModel Create(Reader reader, SqlSource? current = null)
    {
        var worker = new Participant("a", "51", null, null, null, [new("Db.dbo.Run", "1", Sql)]);
        var graph = new GraphDetails(new(["a"], [worker], []));
        return new(reader, reader, LockRow.Build(graph)[0], "local", 0, current ?? SqlSource.Captured,
            new Dictionary<SqlDependency, (int, SqlSource?)> { [new("Db", "dbo", "V", false)] = (1, null) },
            new("Db", 4, "local", "Copy", 8));
    }

    [Test]
    public async Task ManualLookupChecksRestoreIdentityOnlyOnMappedDestination()
    {
        var reader = new Reader();
        var model = Create(reader);
        await model.FetchAsync();
        Assert.That(reader.ExpectedId, Is.EqualTo(8));
        Assert.That(model.Validation.Selection?.Address, Is.EqualTo(new SqlObjectAddress("local", "Copy", "dbo", "Run", 8)));
        await model.EditAsync("other", "Copy", "dbo", "Run");
        Assert.That(model.Validation.Selection, Is.Null);
        await model.FetchAsync();
        Assert.That(reader.ExpectedId, Is.Null);
        await model.EditAsync("local", "Db", "dbo", "Run");
        await model.FetchAsync();
        Assert.That(reader.ExpectedId, Is.Null);
    }

    [Test]
    public async Task FileAndPasteDraftsSurviveSwitchingButStayWithTheirTarget()
    {
        var model = Create(new(), SqlSource.Paste(Sql));
        Assert.That(model.Tab, Is.EqualTo(SqlSourceType.Paste));
        await model.SwitchAsync(SqlSourceType.File);
        await model.LoadFileAsync(Path.Combine("folder", "sample.sql"));
        Assert.That(model.Validation.Selection, Is.EqualTo(SqlSource.FromFile("sample.sql", Sql)));
        await model.SwitchAsync(SqlSourceType.Paste);
        Assert.That(model.Validation.Selection, Is.EqualTo(SqlSource.Paste(Sql)));
        await model.SwitchAsync(SqlSourceType.File);
        Assert.That(model.Validation.Selection?.FileName, Is.EqualTo("sample.sql"));
        model.SelectTarget(model.Targets[1]);
        Assert.That(model.Validation.Selection, Is.Null);
        Assert.That(model.PasteText, Is.Empty);
        Assert.That(model.Address, Is.EqualTo(new SqlObjectAddress("local", "Copy", "dbo", "V", 8)));
    }

    [Test]
    public async Task LateReadCannotReplaceCurrentPreview()
    {
        var pending = new TaskCompletionSource<string>();
        var reader = new Reader { Result = pending.Task };
        var model = Create(reader);
        var fetch = model.FetchAsync();
        await model.SwitchAsync(SqlSourceType.File);
        reader.Result = Task.FromResult(Sql);
        await model.LoadFileAsync("source.sql");
        pending.SetResult("SELECT 2");
        await fetch;
        Assert.That(model.Validation.Selection?.Type, Is.EqualTo(SqlSourceType.File));
        await model.SwitchAsync(SqlSourceType.SqlServer);
        Assert.That(model.Validation.Selection, Is.Null);
    }

    [Test]
    public async Task WrongViewAndReadFailureInvalidateEarlierSelection()
    {
        var reader = new Reader { Result = Task.FromResult("CREATE VIEW dbo.V AS SELECT 1 AS Id") };
        var model = Create(reader);
        model.SelectTarget(model.Targets[1]);
        await model.FetchAsync();
        Assert.That(model.Validation.Selection, Is.Not.Null);
        reader.Result = Task.FromResult("CREATE VIEW dbo.Other AS SELECT 1 AS Id");
        await model.FetchAsync();
        Assert.That(model.Validation.Failed, Is.True);
        Assert.That(model.Validation.Selection, Is.Null);
        reader.Result = Task.FromException<string>(new IOException("Read failed"));
        await model.FetchAsync();
        Assert.That(model.Validation.Message, Is.EqualTo("Read failed"));
        Assert.That(model.Validation.Selection, Is.Null);
    }

    [Test]
    public void DottedNamesCanShareALabelWithoutSharingIdentity()
    {
        var first = new SqlObjectAddress("server", "Db", "dbo", "a.b");
        var second = new SqlObjectAddress("server", "Db", "dbo.a", "b");
        Assert.That(first.DisplayName, Is.EqualTo(second.DisplayName));
        Assert.That(first, Is.Not.EqualTo(second));
    }
}
