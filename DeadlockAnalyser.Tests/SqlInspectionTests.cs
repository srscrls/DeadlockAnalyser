using DeadlockAnalyser.Core;
using NUnit.Framework;

namespace DeadlockAnalyser.Tests;

public class SqlInspectionTests
{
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
}
