using DeadlockAnalyser.Core;
using NUnit.Framework;

namespace DeadlockAnalyser.Tests;

public class StackInspectionTests
{
    [TestCase(false, "dbo.V", "CREATE VIEW dbo.V AS SELECT * FROM dbo.Stamp")]
    [TestCase(true, "dbo.V(1)", "CREATE FUNCTION dbo.V(@id int) RETURNS TABLE AS RETURN (SELECT * FROM dbo.Stamp WHERE Id=@id)")]
    public void MapsWaitingJoinWithoutInventingAFrame(bool function, string join, string definition)
    {
        var waiter = Entry("S", "Waiter");
        var statement = $"SELECT * FROM dbo.A a JOIN {join} v ON v.Id=a.Id";
        var stack = new StackInspection([new("dbo.P", "1", statement)], [null], [waiter]);
        SqlDependency.Apply(stack, [waiter], "Db", new Dictionary<string, SqlSource>
            { ["Db.dbo.V"] = new("Pasted SQL", definition, "") });
        Assert.That(stack.Sources.Single().Hits.Single().Offset, Is.EqualTo(statement.IndexOf("dbo.V")));
        Assert.That(stack.Matches[waiter].Inferred, Is.True);
        Assert.That(stack.Matches[waiter].Sql, Is.EqualTo(statement));
        var dependency = stack.Dependencies[waiter].Single();
        Assert.That(dependency.Hits.Single().Offset, Is.EqualTo(definition.IndexOf("dbo.Stamp")));
        Assert.That(dependency.Text[dependency.Start..dependency.End], Does.StartWith("SELECT"));
    }

    [TestCase("SELECT * FROM other.V")]
    [TestCase("SELECT * FROM dbo.V a JOIN dbo.V b ON a.Id=b.Id")]
    [TestCase("SELECT * FROM dbo.V(1)")]
    [TestCase("SELECT 1 /* FROM dbo.V */")]
    public void SkipsAmbiguousOrUnrelatedDependencies(string statement)
    {
        var waiter = Entry("S", "Waiter");
        var stack = new StackInspection([new("dbo.P", "1", statement)], [null], [waiter]);
        SqlDependency.Apply(stack, [waiter], "Db", new Dictionary<string, SqlSource>
            { ["Db.dbo.V"] = new("Pasted SQL", "CREATE VIEW dbo.V AS SELECT * FROM dbo.Stamp", "") });
        Assert.That(stack.Dependencies, Is.Empty);
        Assert.That(stack.Matches, Is.Empty);
    }

    [Test]
    public void FollowsManuallyLoadedViewFunctionViewAndHighlightsEachJoin()
    {
        var waiter = Entry("S", "Waiter");
        var stack = new StackInspection([new("dbo.P", "1", "SELECT * FROM dbo.OuterView")], [null], [waiter]);
        var definitions = new Dictionary<string, SqlSource>(StringComparer.OrdinalIgnoreCase)
        {
            ["Db.dbo.OuterView"] = new("Pasted SQL", "CREATE VIEW dbo.OuterView AS SELECT * FROM dbo.F(1)", ""),
            ["Db.dbo.F"] = new("From file", "CREATE FUNCTION dbo.F(@i int) RETURNS TABLE AS RETURN (SELECT * FROM dbo.V)", ""),
            ["Db.dbo.V"] = new("SQL Server", "CREATE VIEW dbo.V AS SELECT * FROM dbo.Stamp", "")
        };
        SqlDependency.Apply(stack, [waiter], "Db", definitions);
        Assert.That(stack.SqlPath(waiter, "Db.dbo.P"), Is.EqualTo("P → OuterView → F → V → Stamp"));
        var path = stack.Dependencies[waiter];
        Assert.That(path.Select(s => s.ObjectKind), Is.EqualTo(new[] { "View", "Inline TVF", "View" }));
        Assert.That(path.Select(s => s.Text.Substring(s.Hits.Single().Offset, s.Hits.Single().Length)),
            Is.EqualTo(new[] { "dbo.F", "dbo.V", "dbo.Stamp" }));
        Assert.That(path.All(s => s.Hits.Single().Entry == waiter), Is.True);
        Assert.That(stack.Sources, Has.Length.EqualTo(1));
    }

    [TestCase("dbo.A")]
    [TestCase("dbo.Other")]
    [TestCase("dbo.Stamp a JOIN dbo.Stamp b ON a.Id=b.Id")]
    public void CyclesMissingDefinitionsAndAmbiguousPathsDoNotInventWaits(string inner)
    {
        var waiter = Entry("S", "Waiter");
        var stack = new StackInspection([new("dbo.P", "1", "SELECT * FROM dbo.A")], [null], [waiter]);
        SqlDependency.Apply(stack, [waiter], "Db", new Dictionary<string, SqlSource>
        {
            ["Db.dbo.A"] = new("From file", "CREATE VIEW dbo.A AS SELECT * FROM dbo.B", ""),
            ["Db.dbo.B"] = new("From file", $"CREATE VIEW dbo.B AS SELECT * FROM {inner}", "")
        });
        Assert.That(stack.Dependencies, Is.Empty);
        Assert.That(stack.Matches, Is.Empty);
    }

    [TestCase("CREATE VIEW dbo.Other AS SELECT 1 AS Id")]
    [TestCase("CREATE FUNCTION dbo.V() RETURNS TABLE AS RETURN (SELECT 1 AS Id)")]
    [TestCase("SELECT * FROM dbo.V")]
    public void RejectsWrongManualDefinition(string text)
    {
        var target = new SqlDependency("Db", "dbo", "V", false);
        Assert.Throws<InvalidOperationException>(() => target.Preview(text));
    }

    private static LockEntry Entry(string mode, string role) =>
        new(1, new(new("keylock", "r", "Db.dbo.Stamp", null, [], []), []),
            new(new("p", mode, null), role, null, null));

    [TestCase("CREATE PROC dbo.P AS SELECT 1", "Procedure")]
    [TestCase("CREATE TRIGGER dbo.Tr ON dbo.T AFTER UPDATE AS SELECT 1", "Trigger")]
    [TestCase("CREATE FUNCTION dbo.F() RETURNS TABLE AS RETURN (SELECT 1 AS X)", "Function")]
    [TestCase("CREATE VIEW dbo.V AS SELECT 1 AS X", "View")]
    [TestCase("SELECT 1", "SQL")]
    public void IdentifiesTheDefinitionContainingTheMatchedStatement(string definition, string kind)
    {
        var statement = definition.Contains("AS X") ? "SELECT 1 AS X" : "SELECT 1";
        var sql = SqlInspection.Create(new(null, "1", statement), definition, []);
        Assert.That(sql.ObjectKind, Is.EqualTo(kind));
    }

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
    [TestCase("UPDATE dbo.Fire SET Flag=1", "", true)]
    [TestCase("UPDATE dbo.Fire SET Flag=1", "COMMIT;", false)]
    [TestCase("UPDATE dbo.Other SET Flag=1", "", false)]
    [TestCase("UPDATE other.Fire SET Flag=1", "", false)]
    [TestCase("DELETE FROM dbo.Fire", "", false)]
    public void TracesTheFiringStatementOnlyForTheMatchingTrigger(string fire, string boundary, bool expected)
    {
        var stack = new StackInspection([new("Db.dbo.Tr", "4", Read), new("Db.dbo.Run", "8", fire)],
            [$"CREATE TRIGGER dbo.Tr ON dbo.Fire AFTER UPDATE AS\nBEGIN\nSET NOCOUNT ON;\n{Read};\nEND",
             $"CREATE PROC dbo.Run AS\nBEGIN TRY\nBEGIN TRAN;\n{Write};\nWAITFOR DELAY '00:00:01';\n{boundary}\n\n{fire};\nROLLBACK; END TRY BEGIN CATCH THROW; END CATCH"],
            [Held, Wait]);
        Assert.That(stack.Matches[Wait].FrameIndex, Is.Zero);
        Assert.That(stack.Sources[0].IsTrigger, Is.True);
        Assert.That(stack.Matches.ContainsKey(Held), Is.EqualTo(expected));
        if (!expected) return;
        Assert.That(stack.Matches[Held].FrameIndex, Is.EqualTo(1));
        Assert.That(stack.Matches[Held].Sql, Does.Contain(Write));
        Assert.That(stack.Matches[Held].Inferred, Is.True);
    }

    [TestCase("dbo.WrongTrigger", "")]
    [TestCase("dbo.Tr", "ROLLBACK;")]
    [TestCase("dbo.Tr", "UPDATE dbo.Stamp SET Id=3;")]
    public void RejectsUnverifiedOrAmbiguousTriggerAcquisitions(string name, string beforeRead)
    {
        const string fire = "UPDATE dbo.Fire SET Flag=1";
        var stack = new StackInspection([new(name, "4", Read), new("Db.dbo.Run", "3", fire)],
            [$"CREATE TRIGGER dbo.Tr ON dbo.Fire AFTER UPDATE AS\nBEGIN\n{beforeRead}\n{Read};\nEND",
             $"CREATE PROC dbo.Run AS\n{Write};\n{fire};"], [Held, Wait]);
        Assert.That(stack.Matches.ContainsKey(Held), Is.False);
    }

}
