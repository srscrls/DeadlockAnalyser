using DeadlockAnalyser.Core.Inspection;
using DeadlockAnalyser.Core.Models;
using DeadlockAnalyser.Core.Overview;
using DeadlockAnalyser.Core.Sources;
using NUnit.Framework;

namespace DeadlockAnalyser.Tests.Inspection;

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
            { ["Db.dbo.V"] = SqlSource.Paste(definition) });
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
            { ["Db.dbo.V"] = SqlSource.Paste("CREATE VIEW dbo.V AS SELECT * FROM dbo.Stamp") });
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
            ["Db.dbo.OuterView"] = SqlSource.Paste("CREATE VIEW dbo.OuterView AS SELECT * FROM dbo.F(1)"),
            ["Db.dbo.F"] = SqlSource.FromFile("sample.sql", "CREATE FUNCTION dbo.F(@i int) RETURNS TABLE AS RETURN (SELECT * FROM dbo.V)"),
            ["Db.dbo.V"] = SqlSource.FromServer(new("server", "Db", "dbo", "V"), "CREATE VIEW dbo.V AS SELECT * FROM dbo.Stamp")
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
            ["Db.dbo.A"] = SqlSource.FromFile("sample.sql", "CREATE VIEW dbo.A AS SELECT * FROM dbo.B"),
            ["Db.dbo.B"] = SqlSource.FromFile("sample.sql", $"CREATE VIEW dbo.B AS SELECT * FROM {inner}")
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

    [Test]
    public void ActiveInsertKeepsAliasedUpdateAsAnAlternative()
    {
        const string insert = "INSERT INTO dbo.Stamp SELECT Id FROM dbo.Other WHERE Flag IS NULL";
        const string sql = "CREATE PROC dbo.P AS\nUPDATE s SET Id=1 FROM dbo.Stamp s;\n" + insert;
        var owner = Entry("X", "Owner");
        var waiter = Entry("X", "Waiter") with { Number = 2 };
        var stack = new StackInspection([new("dbo.P", "4", insert[..^1])], [sql], [owner, waiter]);
        var acquisition = stack.Sources.Single().Acquisitions.Single();
        Assert.That(acquisition.Line, Is.EqualTo(3));
        Assert.That(acquisition.AlternativeUpdateLines, Is.EqualTo(new[] { 2 }));
        Assert.That(stack.Matches[owner].Sql, Is.EqualTo(insert));
        Assert.That(stack.Matches[owner].Inferred, Is.True);
        Assert.That(stack.Matches[waiter].Operation, Is.EqualTo("INSERT"));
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

    [TestCase("INSERT INTO dbo.Stamp SELECT Id FROM dbo.Other", "X", "INSERT", 1)]
    [TestCase("INSERT INTO dbo.Stamp VALUES (1), (2)", "X", "INSERT", 1)]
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
    [TestCase("INSERT INTO dbo.Other SELECT Id FROM dbo.Stamp", "X")]
    [TestCase("SELECT * FROM dbo.Stamp", "X")]
    public void DoesNotTreatAnUnrelatedReadOrWriteAsTheHeldLock(string sql, string mode)
    {
        var owner = Entry(mode, "Owner");
        var waiter = Entry(mode, "Waiter") with { Number = 2 };
        var stack = new StackInspection([new("dbo.P", "1", sql)], [null], [owner, waiter]);
        Assert.That(stack.Matches.ContainsKey(owner), Is.False);
    }

    private static LockEntry Indexed(string role, string mode, string index, string name = "Db.dbo.Stamp")
    {
        var entry = Entry(mode, role);
        bool held = role == "Owner";
        return entry with
        {
            Number = held ? 1 : 2,
            Resource = entry.Resource with
            {
                Resource = entry.Resource.Resource with
                {
                    ObjectName = name, IndexName = index,
                    Attributes = new Dictionary<string, string> { ["hobtid"] = held ? "10" : "11" }
                }
            }
        };
    }

    [Test]
    public void HeapLookupReadsIndexAndRowWithOneSelect()
    {
        var held = Indexed("Owner", "S", "IX_Code");
        var wait = Indexed("Waiter", "S", "PK_Stamp");
        var heap = wait.Resource.Resource with { Type = "ridlock", IndexName = null };
        wait = wait with { Resource = wait.Resource with { Resource = heap } };
        var stack = new StackInspection([new("dbo.P", "9", "SELECT Amount FROM dbo.Stamp WHERE Code=1")],
            [null], [held, wait]);
        Assert.That(stack.Matches[held].Inferred, Is.True);
        Assert.That(stack.Matches[held].Sql, Is.EqualTo(stack.Matches[wait].Sql));
    }

    [TestCase("S", " WITH (INDEX(IX_Code), REPEATABLEREAD)", "")]
    [TestCase("RangeS-S", " WITH (INDEX([IX_Code]), HOLDLOCK)", " OPTION (MAXDOP 1")]
    [TestCase("S", "", "")]
    public void LookupReadsTwoIndexesOfOneTable(string mode, string hint, string suffix)
    {
        var held = Indexed("Owner", mode, "IX_Code");
        var wait = Indexed("Waiter", "S", "PK_Stamp");
        string text = $"SELECT Amount FROM dbo.Stamp{hint} WHERE Code=1{suffix}";
        var stack = new StackInspection([new("dbo.P", "9", text)], [null], [held, wait]);
        Assert.That(stack.Matches[held].Inferred, Is.True);
        Assert.That(stack.Matches[held].Sql, Is.EqualTo(stack.Matches[wait].Sql));
        var sql = stack.Sources[0];
        Assert.That(sql.Acquisitions.Single().Line, Is.EqualTo(9));
        Assert.That(sql.Match, Is.EqualTo(suffix == "" ? StatementMatch.Captured : StatementMatch.Partial));
        if (hint.Length > 0)
            Assert.That(sql.Hits.Single(h => h.Offset == text.IndexOf("(", text.IndexOf("INDEX")) + 1).Entry, Is.EqualTo(held));
    }

    [TestCase("dbo.Stamp WITH (INDEX(IX_Other))", "Db.dbo.Stamp")]
    [TestCase("dbo.Stamp s JOIN dbo.Stamp t ON t.Id=s.Id", "Db.dbo.Stamp")]
    [TestCase("dbo.Stamp", "Db.other.Stamp")]
    [TestCase("other.Stamp WITH (INDEX(IX_Code))", "Db.dbo.Stamp")]
    public void DoesNotAttributeUnrelatedOrAmbiguousIndexes(string from, string waitingTable)
    {
        var held = Indexed("Owner", "S", "IX_Code");
        var wait = Indexed("Waiter", "S", "PK_Stamp", waitingTable);
        var stack = new StackInspection([new("dbo.P", "1", $"SELECT * FROM {from}")], [null], [held, wait]);
        Assert.That(stack.Matches.ContainsKey(held), Is.False);
        if (from.StartsWith("other.")) Assert.That(stack.Sources[0].Hits, Is.Empty);
    }

    [Test]
    public void LookupWriterKeepsEarlierClusteredIndexAcquisition()
    {
        var held = Indexed("Owner", "X", "PK_Stamp");
        var wait = Indexed("Waiter", "X", "IX_Code");
        const string active = "UPDATE dbo.Stamp SET Code=201 WHERE Id=1";
        var stack = new StackInspection([new("dbo.P", "2", active)],
            ["CREATE PROC dbo.P AS UPDATE dbo.Stamp SET Amount=3 WHERE Id=1;\n" + active], [held, wait]);
        Assert.That(stack.Matches[held].Sql, Does.Contain("Amount"));
        Assert.That(stack.Matches[wait].Sql, Does.Contain("Code"));
    }

    private const string Read = "SELECT * FROM dbo.Stamp WHERE Id=5";
    private const string Write = "UPDATE dbo.Stamp SET Id=4";
    private static readonly LockEntry Held = Entry("X", "Owner");
    private static readonly LockEntry Wait = Entry("S", "Waiter");

    [Test]
    public void TracesPageConversionToMergeInCallerAcrossLocalTempTableSetup()
    {
        var page = Held.Resource with { Resource = Held.Resource.Resource with { Type = "pagelock" } };
        var held = Entry("IX", "Owner") with { Resource = page };
        var wait = Wait with { Resource = page };
        const string caller = """
            CREATE PROC dbo.Parent AS
            BEGIN TRY
            BEGIN TRANSACTION
            MERGE INTO Stamp AS t USING dbo.Stage AS s ON t.Id=s.Id
            WHEN NOT MATCHED THEN INSERT (Id) VALUES (s.Id);
            DECLARE @ids int;
            EXEC dbo.Child @ids;
            COMMIT;
            END TRY BEGIN CATCH ROLLBACK; END CATCH
            """;
        const string child = """
            CREATE PROC dbo.Child @id int AS
            CREATE TABLE #work (Id int);
            DROP TABLE IF EXISTS #work;
            SELECT * FROM dbo.Stamp s WHERE s.OrderId=@id;
            """;
        var stack = new StackInspection([new("Db.dbo.Child", "4", "SELECT * FROM dbo.Stamp s WHERE s.Or"),
            new("Db.dbo.Parent", "7", "EXEC dbo.Child @id")], [child, caller], [held, wait]);
        Assert.That(stack.Sources.All(s => s.Match == StatementMatch.Partial), Is.True);
        Assert.That(stack.Sources[0].InheritedTransaction, Does.Contain("Frame 2").And.Contain("line 3").And.Contain("COMMIT line 8"));
        Assert.That(stack.Sources[0].Scopes, Is.Empty);
        Assert.That(stack.Matches[held].Sql, Does.StartWith("MERGE INTO"));
        Assert.That(stack.Matches[wait].Sql, Does.EndWith("OrderId=@id"));
        Assert.That(stack.TransactionReason(held), Does.Contain("Frame 2, line 4").And.Contain("likely acquired IX"));
        Assert.That(stack.TransactionReason(wait), Does.Contain("Frame 1, line 4").And.Contain("requests S"));
    }

    [TestCase("COMMIT;")]
    [TestCase("ROLLBACK;")]
    [TestCase("IF 1=1 SELECT 1;")]
    [TestCase("DROP TABLE #work, dbo.Other;")]
    [TestCase("DROP TABLE ##shared;")]
    public void StopsBeforeAssigningCallerTransactionAcrossUnsafeStatements(string barrier)
    {
        var stack = new StackInspection([new("dbo.Child", "3", Read), new("dbo.Parent", "4", "EXEC dbo.Child")],
            [$"CREATE PROC dbo.Child AS\n{barrier}\n{Read}",
             $"CREATE PROC dbo.Parent AS\nBEGIN TRAN;\n{Write};\nEXEC dbo.Child; COMMIT;"], [Held, Wait]);
        Assert.That(stack.Sources[0].InheritedTransaction, Is.Null);
        Assert.That(stack.Matches.ContainsKey(Held), Is.False);
    }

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
