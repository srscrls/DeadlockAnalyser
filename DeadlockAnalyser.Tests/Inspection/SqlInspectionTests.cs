using DeadlockAnalyser.Core.Inspection;
using DeadlockAnalyser.Core.Models;
using DeadlockAnalyser.Core.Overview;
using NUnit.Framework;

namespace DeadlockAnalyser.Tests.Inspection;

public class SqlInspectionTests
{
    [TestCase("3", StatementMatch.Partial)]
    [TestCase("4", StatementMatch.Unverified)]
    public void HandlesOneLineShiftForLongTruncatedFinalWord(string line, StatementMatch expected)
    {
        const string statement = "INSERT INTO dbo.A (Id) SELECT Id FROM dbo.B WHERE Id IS NULL";
        var sql = "CREATE PROC dbo.P AS\n/*Release*/" + statement + ";";
        var result = SqlInspection.Create(new("dbo.P", line, statement[..^1]), sql, []);
        Assert.That(result.Match, Is.EqualTo(expected));
        if (expected == StatementMatch.Partial)
        {
            Assert.That(result.Status, Does.Contain("line 2"));
            Assert.That(sql[result.Start..result.End], Is.EqualTo(statement));
        }
    }

    private static LockEntry Key(string mode = "X", string role = "Owner")
    {
        var key = new Resource("keylock", "r", "Db.dbo.Orders", "PK_Orders", [], []);
        return new(1, new(key, []), new(new("p", mode, role == "Owner" ? null : "convert"), role, null, null));
    }

    [Test]
    public void HighlightsStatementAndTableWithoutMatchingCommentsStringsOrOtherSchemas()
    {
        var frame = new Frame("dbo.UpdateOrder", "3", "UPDATE [dbo].[Orders] SET Id=2");
        var text = "CREATE PROC dbo.UpdateOrder AS\n-- dbo.Orders\nUPDATE [dbo].[Orders]  SET Id=2;\nSELECT 'dbo.Orders' FROM other.Orders;";
        var key = Key();
        var result = SqlInspection.Create(frame, text, [key]);
        Assert.That(result.Confirmed, Is.True);
        Assert.That(text[result.Start..result.End], Is.EqualTo("UPDATE [dbo].[Orders]  SET Id=2"));
        var hit = result.Hits.Single();
        Assert.That(text.Substring(hit.Offset, hit.Length), Is.EqualTo("[dbo].[Orders]"));
        Assert.That(result.Explain(key), Does.Contain("UPDATE").And.Contain("Exclusive"));
    }

    [TestCase("select * from stamp where stampref = @stampRef", StatementMatch.Partial)]
    [TestCase("select * from stamp where stampref =", StatementMatch.Partial)]
    [TestCase("select * from stamp where stampref = @stampRef2", StatementMatch.Exact)]
    public void MatchesCapturedPrefixWithinOneStatement(string captured, StatementMatch expected)
    {
        const string statement = "select * from stamp\n where stampref = @stampRef2";
        var sql = $"CREATE PROC dbo.P AS\n{statement}; SELECT 1;";
        var result = SqlInspection.Create(new("dbo.P", "2", captured), sql, []);
        Assert.That(result.Match, Is.EqualTo(expected));
        Assert.That(result.Confirmed, Is.EqualTo(expected == StatementMatch.Exact));
        Assert.That(sql[result.Start..result.End], Is.EqualTo(statement));
    }

    [TestCase("2", "SELECT * FROM Orders WHERE Id=@id1; SELECT * FROM Orders WHERE Id=@id2;")]
    [TestCase("1", "SELECT * FROM Orders WHERE Id=@id1;")]
    [TestCase("2", "SELECT * FROM Orders WHERE Id=@other;")]
    public void RejectsAmbiguousMisplacedOrChangedPrefixes(string line, string body)
    {
        var result = SqlInspection.Create(new("dbo.P", line, "SELECT * FROM Orders WHERE Id=@id"),
            "CREATE PROC dbo.P AS\n" + body, []);
        Assert.That(result.Match, Is.EqualTo(StatementMatch.Unverified));
    }

    [TestCase("SELECT * FROM Orders o JOIN Sources s ON o.SourceId = s.Or", "derSourceId")]
    [TestCase("SELECT * FROM Orders WHERE Id = 1 ORDER B", "Y Id")]
    public void MatchesTruncatedWordAcrossKeywordBoundary(string captured, string suffix)
    {
        var statement = captured + suffix;
        var sql = $"CREATE PROC dbo.P AS\n{statement}; SELECT 2;";
        var result = SqlInspection.Create(new("dbo.P", "2", captured), sql, []);
        Assert.That(result.Match, Is.EqualTo(StatementMatch.Partial));
        Assert.That(sql[result.Start..result.End], Is.EqualTo(statement));
    }

    [TestCase("@id", StatementMatch.Partial)]
    [TestCase("@id2", StatementMatch.Exact)]
    public void SeparatesEarlierWriteFromWaitingRead(string parameter, StatementMatch expected)
    {
        const string write = "UPDATE dbo.Orders SET Id=@id1";
        const string read = "SELECT * FROM dbo.Orders WHERE Id=";
        var sql = $"CREATE PROC dbo.P AS\nBEGIN TRANSACTION\n{write}\nWAITFOR DELAY '00:00:30'\n{read}@id2";
        var held = Key();
        var result = SqlInspection.Create(new("dbo.P", "5", read + parameter), sql, [held, Key("S", "Waiter")]);
        var acquisition = result.Acquisitions.Single();
        Assert.That(acquisition.Entry, Is.EqualTo(held));
        Assert.That(acquisition.Line, Is.EqualTo(3));
        Assert.That(sql[acquisition.Start..acquisition.End], Is.EqualTo(write));
        Assert.That(result.Match, Is.EqualTo(expected));
        Assert.That(sql[result.Start..result.End], Is.EqualTo(read + "@id2"));
        Assert.That(result.Explain(held), Does.Contain("UPDATE").And.Contain("Likely"));
    }

    [Test]
    public void AmbiguousWritesAreNotAttributedToAHeldLock()
    {
        const string read = "SELECT * FROM dbo.Orders";
        var sql = $"CREATE PROC dbo.P AS\nDELETE dbo.Orders WHERE Id=1; DELETE dbo.Orders WHERE Id=2;\n{read}";
        var held = Key();
        var result = SqlInspection.Create(new("dbo.P", "3", read), sql, [held]);
        Assert.That(result.Acquisitions, Is.Empty);
        Assert.That(result.Explain(held), Does.Not.Contain("DELETE").And.Not.Contain("Likely held"));
    }

    [TestCase("UPDATE dbo.Orders SET Id=1; COMMIT;")]
    [TestCase("UPDATE dbo.Orders SET Id=1; ROLLBACK;")]
    [TestCase("UPDATE dbo.Orders SET Id=1; DELETE FROM dbo.Orders;")]
    [TestCase("INSERT INTO dbo.Other SELECT * FROM dbo.Orders;")]
    [TestCase("IF @flag=1 UPDATE dbo.Orders SET Id=1;")]
    [TestCase("UPDATE other.Orders SET Id=1;")]
    public void AvoidsUnsupportedHeldLockAttribution(string preceding)
    {
        const string read = "SELECT * FROM dbo.Orders";
        var sql = $"CREATE PROC dbo.P AS\n{preceding}\n{read};";
        var result = SqlInspection.Create(new("dbo.P", "3", read), sql, [Key()]);
        Assert.That(result.Match, Is.EqualTo(StatementMatch.Exact));
        Assert.That(result.Acquisitions, Is.Empty);
    }

    [TestCase("X", "S", null, true)]
    [TestCase("S", "U", null, false)]
    [TestCase("U", "U", null, true)]
    [TestCase("IX", "IX", null, false)]
    [TestCase("SIX", "S", null, true)]
    [TestCase("X", "S", "convert", false)]
    [TestCase("X", "S", "wait", false)]
    [TestCase("Unknown", "S", null, false)]
    public void OnlyReportsKnownConflictsWithGrantedOwners(string mode, string request, string? type, bool blocks)
    {
        var wait = Key(request, "Waiter");
        var owner = new RequestDetails(new("other", mode, type), "Owner", null, null);
        var self = new RequestDetails(new("p", "X", null), "Owner", null, null);
        var resource = wait.Resource with { Requests = [wait.Link, owner, self] };
        var evidence = LockExplanation.Evidence(wait with { Resource = resource, Candidate = new("Id=72") });
        Assert.That(evidence.Contains("Blocked by other"), Is.EqualTo(blocks));
        Assert.That(evidence, Does.Contain("Id=72").And.Not.Contain("Blocked by p"));
        Assert.That(LockExplanation.Evidence(new(1, resource, owner)).Contains("Blocks p"), Is.EqualTo(blocks));
    }

    [TestCase("SELECT * FROM dbo.Orders", "S", "shared access")]
    [TestCase("UPDATE dbo.Orders SET Id=2", "X", "qualifying rows")]
    [TestCase("DELETE FROM dbo.Orders", "X", "being removed")]
    [TestCase("INSERT INTO dbo.Orders VALUES (2)", "X", "new rows")]
    [TestCase("MERGE dbo.Orders AS t USING dbo.Source AS s ON t.Id=s.Id WHEN MATCHED THEN DELETE;", "X", "selected action")]
    public void ExplainsWaitingOperation(string sql, string mode, string expected)
    {
        var entry = Key(mode, "Waiter");
        var inspection = SqlInspection.Create(new(null, null, sql), null, [entry]);
        Assert.That(inspection.Explain(entry), Does.Contain(expected));
    }

    [Test]
    public void QueuedOwnerIsNeverDisplayedAsAGrantedBlocker()
    {
        var held = Key("IX", "Owner");
        var queued = held with { Link = held.Link with { Request = new("other", "S", "convert") } };
        var resource = held.Resource with { Requests = [held.Link, queued.Link] };
        queued = queued with { Resource = resource };
        Assert.That(LockExplanation.BlockersAndWaiters(queued), Is.Empty);
        Assert.That(LockExplanation.Reason(queued, null), Does.Contain("queued"));
    }

    [TestCase("SELECT", "S,IS")]
    [TestCase("UPDATE", "U,X,IX")]
    [TestCase("DELETE", "U,X,IX")]
    [TestCase("INSERT", "X,IX")]
    [TestCase("MERGE", "S or U,X,IX")]
    [TestCase("Unknown", "")]
    public void TypicalModeRowsFollowTheMatchedOperation(string operation, string expected)
    {
        var match = new StatementLock(0, operation, "", "", false);
        Assert.That(string.Join(",", match.TypicalModes.Select(m => m.Mode)), Is.EqualTo(expected));
    }

    [Test]
    public void ChangedDefinitionUsesUnverifiedLine()
    {
        var key = Key();
        var result = SqlInspection.Create(new("dbo.P", "2", "DELETE dbo.Orders"),
            "CREATE PROC dbo.P AS\nSELECT * FROM dbo.Orders;", [key]);
        Assert.That(result.Confirmed, Is.False);
        Assert.That(result.Text[result.Start..result.End], Is.EqualTo("SELECT * FROM dbo.Orders;"));
        Assert.That(result.Explain(key), Does.Contain("No verified"));
    }

    [Test]
    public void DisambiguatesRepeatedStatementsByLine()
    {
        var frame = new Frame("dbo.P", "3", "SELECT 1");
        var text = "CREATE PROC dbo.P AS\nSELECT 1;\nSELECT 1;";
        Assert.That(SqlInspection.Create(frame, text, []).Start, Is.EqualTo(text.LastIndexOf("SELECT", StringComparison.Ordinal)));
        Assert.That(SqlInspection.Create(frame with { Line = null }, text, []).Confirmed, Is.False);
    }

    [Test]
    public void HandlesIncompleteFrameAndConversion()
    {
        var entry = Key("X", "Waiter");
        var result = SqlInspection.Create(new(null, null, "SELECT * FROM dbo.Orders WHERE ("), null, [entry]);
        Assert.That(result.Hits, Has.Count.EqualTo(1));
        Assert.That(result.Explain(entry), Does.Contain("mode change"));
    }

    [Test]
    public void OnlyMatchesIndexInHint()
    {
        var result = SqlInspection.Create(new(null, null,
            "SELECT PK_Orders FROM dbo.Orders WITH (INDEX(PK_Orders))"), null, [Key()]);
        Assert.That(result.Hits, Has.Count.EqualTo(2));
    }

    [Test]
    public void ProcedureLinkTargetsFirstNamedFrameAfterAdHocSql()
    {
        var worker = new ProcessDetails(new("a", "51", null, null, null,
            [new("adhoc", "1", "SELECT 1"), new("Db.dbo.P", "3", "SELECT 2"),
             new("Db.dbo.Caller", "9", "EXEC dbo.P")]), false);
        Assert.That(worker.HasProcedure, Is.True);
        Assert.That(worker.ProcedureFrameIndex, Is.EqualTo(1));
        Assert.That(worker.Procedure, Is.EqualTo("Db.dbo.P"));
    }

    [Test]
    public void UnnamedFramesDoNotOfferProcedureLookup()
    {
        var worker = new ProcessDetails(new("a", "51", null, null, null,
            [new(null, null, ""), new("UNKNOWN", null, ""), new("AdHoc", "1", "SELECT 1")]), false);
        Assert.That(worker.HasProcedure, Is.False);
        Assert.That(worker.ProcedureFrameIndex, Is.EqualTo(-1));
        Assert.That(worker.DisplayProcedure, Is.EqualTo("SQL batch"));
    }

    [Test]
    public void RecoveredSelectKeepsOriginalOffsetsAndCapturedLineNumbers()
    {
        const string sql = "SELECT Id\r\nFROM dbo.Orders OPTION (MAXDOP";
        var result = SqlInspection.Create(new(null, "42", sql), null, [Key("S", "Waiter")]);
        Assert.That(result.Match, Is.EqualTo(StatementMatch.Partial));
        Assert.That(result.Text[result.Start..result.End], Is.EqualTo(sql));
        var hit = result.Hits.Single();
        Assert.That(result.Text.Substring(hit.Offset, hit.Length), Is.EqualTo("dbo.Orders"));
        Assert.That(result.LineAt(hit.Offset), Is.EqualTo(43));
        Assert.That(hit.Tentative, Is.False);
    }

    [Test]
    public void AmbiguousSameLineReadsDoNotInferEarlierLocksOrTransactionScope()
    {
        const string read = "SELECT Id FROM dbo.Orders";
        var text = $"BEGIN TRAN;\nUPDATE dbo.Orders SET Id=2;\n{read}; {read};\nCOMMIT;";
        var result = SqlInspection.Create(new("dbo.P", "3", read), text, [Key()]);
        Assert.That(result.Match, Is.EqualTo(StatementMatch.Unverified));
        Assert.That(result.Hits, Has.Count.EqualTo(3));
        Assert.That(result.Acquisitions, Is.Empty);
        Assert.That(result.Scopes, Is.Empty);
    }

    [Test]
    public void PartialReadKeepsTransactionScopeAndEarlierAcquisitionLine()
    {
        const string read = "SELECT Id FROM dbo.Orders WHERE Id=@OrderId";
        var text = $"BEGIN TRAN;\r\nUPDATE dbo.Orders SET Id=2;\r\n{read};\r\nCOMMIT;";
        var held = Key();
        var result = SqlInspection.Create(new("dbo.P", "3", read[..^2]), text, [held]);
        Assert.That(result.Match, Is.EqualTo(StatementMatch.Partial));
        Assert.That(result.Text[result.Start..result.End], Is.EqualTo(read));
        Assert.That(result.StatementLine(held), Is.EqualTo(2));
        Assert.That(result.Scopes.Single().HasEnd, Is.True);
        var write = result.Acquisitions.Single();
        Assert.That(result.Text[write.Start..write.End], Does.StartWith("UPDATE dbo.Orders SET Id=2"));
    }
}
