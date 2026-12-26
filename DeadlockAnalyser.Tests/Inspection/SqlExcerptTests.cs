using DeadlockAnalyser.Core.Inspection;
using DeadlockAnalyser.Core.Overview;
using DeadlockAnalyser.ViewModels.Inspection;
using NUnit.Framework;

namespace DeadlockAnalyser.Tests.Inspection;

public class SqlExcerptTests
{
    private static readonly LockEntry Held = new(1, new(new("keylock", "r", "Db.dbo.T", null, [], []), []),
        new(new("p", "X", null), "Owner", null, null));
    private static readonly LockEntry Wait = Held with
    {
        Number = 2, Link = new(new("p", "S", "wait"), "Waiter", null, null)
    };

    [TestCase("\r\n")]
    [TestCase("\n")]
    [TestCase("\r")]
    public void KeepsOriginalLinesAndOnlyContainedHighlights(string newline)
    {
        var sql = string.Join(newline, "BEGIN TRAN", "UPDATE dbo.T", "SET Id=2;", "SELECT *", "FROM dbo.T;");
        int write = sql.IndexOf("UPDATE", StringComparison.Ordinal);
        int read = sql.IndexOf("SELECT", StringComparison.Ordinal);
        int first = sql.IndexOf("dbo.T", StringComparison.Ordinal);
        int last = sql.LastIndexOf("dbo.T", StringComparison.Ordinal);
        var source = new SqlInspection(sql, read, sql.Length, "", [new(Held, first, 5), new(Wait, last, 5)], StatementMatch.Exact)
        {
            FirstLine = 41,
            Acquisitions = [new(Held, write, read - newline.Length, 42, "UPDATE")],
            Scopes = [new(0, sql.Length, "Transaction")]
        };
        var held = SqlExcerpt.Slice(source, write, read - newline.Length);
        var requested = SqlExcerpt.Slice(source, read, sql.Length);
        Assert.That(held.FirstLine, Is.EqualTo(42));
        Assert.That(held.StatementLine(Held), Is.EqualTo(42));
        Assert.That(held.Acquisitions.Single().Start, Is.Zero);
        Assert.That(held.Start, Is.EqualTo(-1));
        Assert.That(held.Hits.Single().Offset, Is.EqualTo(first - write));
        Assert.That(requested.Acquisitions, Is.Empty);
        Assert.That(requested.FirstLine, Is.EqualTo(44));
        Assert.That(requested.StatementLine(Wait), Is.EqualTo(source.StatementLine(Wait)));
        Assert.That(requested.Hits.Single().Offset, Is.EqualTo(last - read));
        Assert.That(requested.Scopes, Is.Empty);
        Assert.That(requested.LineAt(last - read), Is.EqualTo(45));
        Assert.That(source.Scopes, Has.Count.EqualTo(1));
    }

    [Test]
    public void DoesNotInventLineForUnmatchedDefinition()
    {
        var sql = SqlInspection.Create(new("Db.dbo.P", "0", "SELECT * FROM dbo.T"), "SELECT 1", [Wait]);
        Assert.That(sql.StatementLine(Wait), Is.Null);
    }

    [Test]
    public void OnlyRevealsWaitingHighlightWhenRequested()
    {
        const string update = "UPDATE dbo.T SET Id=2";
        var stack = new StackInspection([new("dbo.P", "1265", update)], [null], [Held, Wait with
        {
            Link = new(new("p", "X", "wait"), "Waiter", null, null)
        }]);
        var request = stack.Matches.Keys.Single(k => k.Pending);
        var early = StatementView.ForFrame(stack, 0, Held, null, true);
        var late = StatementView.ForFrame(stack, 0, Held, request, true);
        Assert.That(early.Sql.StatementLine(Held), Is.EqualTo(1265));
        Assert.That(early.Sql.Start, Is.EqualTo(-1));
        Assert.That(early.Requests, Is.Empty);
        Assert.That(late.Requests.Single(), Is.EqualTo(request));
        Assert.That(late.Sql.StatementLine(request), Is.EqualTo(1265));
        Assert.That(late.Focus, Is.Zero);
    }
}
