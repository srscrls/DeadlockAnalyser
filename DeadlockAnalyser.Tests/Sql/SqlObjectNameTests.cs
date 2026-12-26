using DeadlockAnalyser.Core.Inspection;
using DeadlockAnalyser.Core.Models;
using DeadlockAnalyser.Core.Overview;
using DeadlockAnalyser.Core.Resources;
using DeadlockAnalyser.Core.Sources;
using DeadlockAnalyser.Core.Sql;
using NUnit.Framework;

namespace DeadlockAnalyser.Tests.Sql;

public class SqlObjectNameTests
{
    [TestCase("[Trading.Database].[ord.ers].[Order.History]", "Trading.Database", "ord.ers", "Order.History")]
    [TestCase(" \"A.B\" . [x]]y] . \"a\"\"b\" ", "A.B", "x]y", "a\"b")]
    [TestCase("DB..Orders", "DB", null, "Orders")]
    [TestCase("dbo.Orders", null, "dbo", "Orders")]
    [TestCase("[Order.Detail]", null, null, "Order.Detail")]
    public void RoundTripsComponents(string input, string? database, string? schema, string name)
    {
        var id = new SqlObjectName(database, schema, name);
        Assert.That(SqlObjectNameParser.Parse(input), Is.EqualTo(id));
        Assert.That(SqlObjectNameParser.Parse(id.Qualified), Is.EqualTo(id));
    }

    [TestCase("db.dbo.[unfinished")]
    [TestCase("db.dbo.[wrong]tail")]
    [TestCase("db.dbo.")]
    [TestCase("a.b.c.d.e")]
    [TestCase("db.dbo.\"unfinished")]
    public void InvalidNamesNeverResolveToAShorterObject(string text)
    {
        Assert.That(SqlObjectNameParser.Parse(text), Is.Null);
        Assert.That(SqlObjectName.ShortLabel(text), Is.EqualTo(text));
        Assert.That(ProcedureAddress.Named(new(text, "1", "SELECT 1")), Is.False);
    }

    [Test]
    public void ResourceAndProcedureLookupAgreeOnDecodedParts()
    {
        const string text = "[host.local].[Trade.Db].[s]]x].[Order.Detail]";
        var frame = new Frame(text, "1", "SELECT 1");
        var worker = new ProcessDetails(new("p", "51", null, null, null, [frame]), false);
        var resource = new Resource("keylock", "r", text, "PK", [], []);
        var locator = ResourceLocator.From(new([], [worker.Process], [resource]), resource);
        Assert.That(SqlObjectNameParser.Parse(text)?.Server, Is.EqualTo("host.local"));
        Assert.That(ProcedureAddress.Address(worker, frame), Is.EqualTo(("Trade.Db", "s]x", "Order.Detail")));
        Assert.That((locator.Database, locator.Schema, locator.Table), Is.EqualTo(("Trade.Db", "s]x", "Order.Detail")));
        Assert.That(SqlObjectName.ShortLabel(text), Is.EqualTo("[s]]x].[Order.Detail]"));
    }

    [Test]
    public void DatabaseGuidUsesProcessDatabaseAndPreservesProcedureName()
    {
        var frame = new Frame($"[{Guid.NewGuid()}].dbo.[Order.Save]", "1", "SELECT 1");
        var process = new Participant("p", "51", null, null, null, [frame])
            { Attributes = new Dictionary<string, string> { ["currentdbname"] = "Trade.Db" } };
        var worker = new ProcessDetails(process, false);
        Assert.That(worker.DisplayProcedure, Is.EqualTo("dbo.[Order.Save]"));
        Assert.That(ProcedureAddress.Address(worker, frame), Is.EqualTo(("Trade.Db", "dbo", "Order.Save")));
    }

    private static LockEntry Waiter(string name) => new(1,
        new(new("keylock", "r", name, "PK", [], []), []),
        new(new("p", "S", "wait"), "Waiter", null, null));

    [TestCase("dbo.[Order.History]", 1)]
    [TestCase("[Order.History]", 1)]
    [TestCase("[Trade.Db]..[Order.History]", 1)]
    [TestCase("[other].[Order.History]", 0)]
    [TestCase("dbo.History", 0)]
    [TestCase("[Other.Db].dbo.[Order.History]", 0)]
    public void OnlyMatchingReferencesAreHighlighted(string reference, int count)
    {
        var waiter = Waiter("[Trade.Db].[dbo].[Order.History]");
        var sql = $"SELECT * FROM {reference}";
        var result = SqlInspection.Create(new(null, "1", sql), null, [waiter]);
        Assert.That(result.Hits, Has.Count.EqualTo(count));
        if (count == 1)
        {
            var hit = result.Hits.Single();
            Assert.That(sql.Substring(hit.Offset, hit.Length), Is.EqualTo(reference));
        }
    }

    [Test]
    public void DependencyKeysPreserveBoundariesThroughViewLookup()
    {
        var expected = new SqlDependency("Db", "dbo", "x.V", false);
        var other = new SqlDependency("Db", "dbo.x", "V", false);
        Assert.That(expected.Key, Is.Not.EqualTo(other.Key));
        var waiter = Waiter("Db.\"s.x\".[Orders]]1]");
        var stack = new StackInspection([new("dbo.P", "1", "SELECT * FROM dbo.[x.V]")], [null], [waiter]);
        SqlDependency.Apply(stack, [waiter], "Db", new Dictionary<string, SqlSource>
        {
            [expected.Key] = SqlSource.Paste("CREATE VIEW dbo.[x.V] AS SELECT * FROM [s.x].[Orders]]1]"),
            [other.Key] = SqlSource.Paste("CREATE VIEW [dbo.x].V AS SELECT 1 AS Id")
        });
        Assert.That(stack.Dependencies[waiter].Single().DependencyName, Is.EqualTo("x.V"));
    }
}
