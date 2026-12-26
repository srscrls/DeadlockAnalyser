using System.Data;
using DeadlockAnalyser.Core.Resources.Pages;
using DeadlockAnalyser.Infrastructure.SqlServer.Resources;
using Microsoft.Data.SqlClient;
using NUnit.Framework;

namespace DeadlockAnalyser.Tests.Resources;

public class ResourceResolutionTests
{
    private static readonly IndexMetadata Index = new("[dbo].[Orders]", "[IX_Orders]",
        ["[CustomerId]", "[Id]"], false, false, null, null, null, 0);

    [TestCase(false, "[CustomerId], [Id]")]
    [TestCase(true, "*")]
    public void BothProjectionsUseTheCapturedIndexAndPartition(bool fullRow, string projection)
    {
        using var cmd = new SqlCommand();
        var metadata = Index with
        {
            Filter = "[Active] = 1",
            Partition = "$PARTITION.[Years]([OrderDate]) = @partition",
            PartitionNumber = 3
        };
        KeyLookupQueryBuilder.Configure(cmd, metadata, "(123456789abc)", fullRow);
        Assert.That(cmd.CommandText, Does.Contain($"TOP (2) {projection} FROM [dbo].[Orders] WITH (INDEX([IX_Orders]))"));
        Assert.That(cmd.CommandText, Does.Contain("([Active] = 1) AND $PARTITION.[Years]([OrderDate]) = @partition"));
        Assert.That(cmd.CommandText, Does.Contain("RECOMPILE").And.Not.Contain("123456789abc"));
        Assert.That(cmd.Parameters["@partition"].Value, Is.EqualTo(3));
        Assert.That(cmd.Parameters["@lockResource"].Value, Is.EqualTo("(123456789abc)"));
    }

    [Test]
    public void HeapUsesRidAndForcesHeapAccess()
    {
        using var cmd = new SqlCommand();
        KeyLookupQueryBuilder.Configure(cmd, Index with { Index = "0", Keys = [] }, "1:27:3", false);
        Assert.That(cmd.CommandText, Does.Contain("TOP (2) *").And.Contain("INDEX(0)").And.Not.Contain("RECOMPILE"));
        Assert.That(cmd.Parameters["@lockResource"].Value, Is.EqualTo("1:27:3"));
    }

    [TestCase(0, "No current match")]
    [TestCase(2, "Multiple rows")]
    public async Task WithholdsRowsUnlessExactlyOneMatches(int count, string reason)
    {
        using var rows = new DataTable();
        rows.Columns.Add("Id");
        rows.Columns.Add("CustomerId");
        for (int i = 0; i < count; i++) rows.Rows.Add("1", "2");
        using var reader = rows.CreateDataReader();
        var result = await KeyRecordResultReader.ReadAsync(reader, Index, "123456789abc", null, default);
        Assert.That(result.Key, Is.Null);
        Assert.That(result.Columns, Is.Empty);
        Assert.That(result.Report, Does.Contain(reason));
    }

    [Test]
    public async Task FullRowKeepsKeyOrderAndDuplicateDiscriminator()
    {
        using var rows = new DataTable();
        rows.Columns.Add("Id");
        rows.Columns.Add("CustomerId");
        rows.Columns.Add("Details", typeof(byte[]));
        rows.Rows.Add("1", "42", new byte[] { 0, 255 });
        using var reader = rows.CreateDataReader();
        var metadata = Index with { NonUniqueClustered = true };
        var result = await KeyRecordResultReader.ReadAsync(reader, metadata, "123456789abc", null, default);
        Assert.That(result.Key?.Value, Is.EqualTo("CustomerId = 42 · Id = 1"));
        Assert.That(result.Key?.Hash, Is.EqualTo("123456789abc"));
        Assert.That(result.Columns["Details"], Is.EqualTo("0x00FF"));
    }

    [TestCase(100001L, false, false, "scan limit")]
    [TestCase(100000L, true, false, "Partition metadata")]
    [TestCase(100000L, false, true, "filter definition")]
    public async Task RejectsUnsafeScansBeforeBuildingLookup(long rows, bool partitioned, bool filtered, string reason)
    {
        using var catalog = new DataTable();
        catalog.Columns.Add("EstimatedRows", typeof(long));
        catalog.Columns.Add("FunctionId", typeof(int));
        catalog.Columns.Add("QuotedFunction");
        catalog.Columns.Add("HasFilter", typeof(bool));
        catalog.Columns.Add("FilterDefinition");
        catalog.Rows.Add(rows, partitioned ? 1 : DBNull.Value, DBNull.Value, filtered, DBNull.Value);
        using var reader = catalog.CreateDataReader();
        var result = await IndexMetadataReader.ReadCatalogAsync(reader, default);
        Assert.That(result.Metadata, Is.Null);
        Assert.That(result.Failure, Does.Contain(reason));
    }

    [TestCase("m_pageId")]
    [TestCase("Metadata: ObjectId")]
    [TestCase("Metadata: IndexId")]
    [TestCase("Metadata: PartitionId")]
    public void WithholdsPageWhenHeaderChanges(string field)
    {
        var owner = new PageOwnership(1, 27, 12, 2, 123456789012);
        PageField[] fields =
        [
            new("PAGE HEADER:", "", "m_pageId", "(1:27)"),
            new("PAGE HEADER:", "", "Metadata: ObjectId", "12"),
            new("PAGE HEADER:", "", "Metadata: IndexId", "2"),
            new("PAGE HEADER:", "", "Metadata: PartitionId", "123456789012")
        ];
        owner.Verify(fields);
        Assert.Throws<InvalidOperationException>(() => owner.Verify(fields.Where(f => f.Field != field)));
        Assert.Throws<InvalidOperationException>(() => owner.Verify(fields.Select(f =>
            f.Field == field ? f with { Value = "999" } : f)));
    }
}
