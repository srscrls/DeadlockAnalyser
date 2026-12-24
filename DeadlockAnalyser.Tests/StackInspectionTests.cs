using DeadlockAnalyser.Core;
using NUnit.Framework;

namespace DeadlockAnalyser.Tests;

public class StackInspectionTests
{
    private static LockEntry Entry(string mode, string role) =>
        new(1, new(new("keylock", "r", "Db.dbo.Stamp", null, [], []), []),
            new(new("p", mode, null), role, null, null));

    [TestCase("UPDATE o SET Id=2 FROM dbo.Stamp o JOIN @ids i ON i.Id=o.Id", "X", "UPDATE", 1)]
    [TestCase("INSERT INTO dbo.Log SELECT (SELECT Id FROM Stamp WHERE Id=p.Id) FROM Stamp p", "S", "INSERT", 2)]
    public void ActiveStatementCanOwnAndRequestDifferentKeys(string sql, string mode, string operation, int references)
    {
        var owner = Entry(mode, "Owner");
        var waiter = Entry(mode, "Waiter") with { Number = 2 };
        var stack = new StackInspection([new("dbo.P", "1265", sql)], [null], [owner, waiter]);
        var source = stack.Sources.Single();
        Assert.That(source.FirstLine, Is.EqualTo(1265));
        Assert.That(source.Acquisitions.Single().Line, Is.EqualTo(1265));
        Assert.That(stack.Matches[owner].Inferred, Is.True);
        Assert.That(stack.Matches[owner].Operation, Is.EqualTo(operation));
        Assert.That(stack.Matches[waiter].Sql, Is.EqualTo(stack.Matches[owner].Sql));
        Assert.That(source.Hits.Count(h => h.Entry == owner), Is.EqualTo(references));
        Assert.That(owner.Location, Does.Contain("Key · r"));
    }

    [TestCase("UPDATE o SET Id=1 FROM dbo.Other o JOIN dbo.Stamp s ON s.Id=o.Id", "X")]
    [TestCase("INSERT INTO dbo.Stamp SELECT Id FROM dbo.Other", "S")]
    [TestCase("SELECT * FROM dbo.Stamp", "X")]
    public void DoesNotTreatAnUnrelatedReadOrWriteAsTheHeldLock(string sql, string mode)
    {
        var owner = Entry(mode, "Owner");
        var waiter = Entry(mode, "Waiter") with { Number = 2 };
        var stack = new StackInspection([new("dbo.P", "1", sql)], [null], [owner, waiter]);
        Assert.That(stack.Matches.ContainsKey(owner), Is.False);
    }

    private const string Read = "SELECT * FROM dbo.Stamp WHERE Id=5";
    private const string Write = "UPDATE dbo.Stamp SET Id=4";
    private static readonly LockEntry Held = Entry("X", "Owner");
    private static readonly LockEntry Wait = Entry("S", "Waiter");

    [TestCase("", "EXEC dbo.Child", true)]
    [TestCase("COMMIT;", "EXEC dbo.Child", false)]
    [TestCase("ROLLBACK;", "EXEC dbo.Child", false)]
    [TestCase("", "EXEC dbo.Other", false)]
    [TestCase("", "EXEC other.Child", false)]
    [TestCase("UPDATE dbo.Stamp SET Id=9;", "EXEC dbo.Child", false)]
    public void ChecksOuterAcquisition(string barrier, string call, bool expected)
    {
        var stack = new StackInspection([new("Db.dbo.Child", "2", Read), new("Db.dbo.Parent", "5", call)],
            [$"CREATE PROC dbo.Child AS\n{Read}",
             $"CREATE PROC dbo.Parent AS\nBEGIN TRANSACTION\n{Write};\n{barrier}\n{call};\nCOMMIT;"], [Held, Wait]);
        Assert.That(stack.Matches[Wait].Operation, Is.EqualTo("SELECT"));
        Assert.That(stack.Matches.ContainsKey(Held), Is.EqualTo(expected));
        if (!expected) return;
        Assert.That(stack.Matches[Held].FrameIndex, Is.EqualTo(1));
        Assert.That(stack.Matches[Held].Operation, Is.EqualTo("UPDATE"));
        Assert.That(stack.Sources[1].Scopes.Single().Label, Does.Contain("COMMIT"));
        Assert.That(stack.Explain(Held), Does.Contain("Frame 2").And.Contain("Typical"));
    }

    [Test]
    public void ChildAndParentWritesAreAmbiguous()
    {
        var stack = new StackInspection([new("Db.dbo.Child", "3", Read), new("Db.dbo.Parent", "3", "EXEC dbo.Child")],
            [$"CREATE PROC dbo.Child AS\n{Write};\n{Read}",
             $"CREATE PROC dbo.Parent AS\n{Write};\nEXEC dbo.Child;"], [Held, Wait]);
        Assert.That(stack.Matches.ContainsKey(Held), Is.False);
        Assert.That(stack.Sources.All(s => s.Acquisitions.Count == 0), Is.True);
    }

    [Test]
    public void TriggerBodyIsSeparateFromExplicitTransaction()
    {
        var text = $"CREATE TRIGGER dbo.Tr ON dbo.Other AFTER UPDATE AS\nBEGIN\n{Write};\n{Read};\nEND";
        var stack = new StackInspection([new("dbo.Tr", "4", Read)], [text], [Held, Wait]);
        var scope = stack.Sources[0].Scopes.Single();
        Assert.That(scope.Label, Does.Contain("Trigger"));
        Assert.That(text[scope.Start..scope.End], Does.Contain(Write).And.Contain(Read));
        Assert.That(stack.Matches[Held].Operation, Is.EqualTo("UPDATE"));
    }

    [TestCase("ROLLBACK", "ROLLBACK")]
    [TestCase("", "end unknown")]
    public void TransactionCoversActiveStatement(string ending, string label)
    {
        var text = $"CREATE PROC dbo.P AS\nBEGIN TRANSACTION\n{Write};\n{Read};\n{ending}";
        var sql = SqlInspection.Create(new("dbo.P", "4", Read), text, [Held, Wait]);
        var scope = sql.Scopes.Single();
        Assert.That(scope.Label, Does.Contain(label));
        Assert.That(scope.HasEnd, Is.EqualTo(ending.Length > 0));
        Assert.That(text[scope.Start..scope.End], Does.Contain(Write).And.Contain(Read));
    }

    [Test]
    public void AdHocInputIsAnInference()
    {
        var stack = new StackInspection([new("adhoc", null, "unknown")], [null], [Held, Wait],
            $"BEGIN TRANSACTION\n{Write}\n{Read}");
        Assert.That(stack.Matches[Wait].Confidence, Does.Contain("Inferred"));
        Assert.That(stack.Matches[Held].Operation, Is.EqualTo("UPDATE"));
        Assert.That(stack.Sources[0].Scopes, Has.Count.EqualTo(1));
        Assert.That(StackInspection.InferRead($"{Read};{Read}", [Wait]), Is.Null);
    }
}
