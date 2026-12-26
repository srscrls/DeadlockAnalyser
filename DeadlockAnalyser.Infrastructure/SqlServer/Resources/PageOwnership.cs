using DeadlockAnalyser.Core.Resources.Pages;

namespace DeadlockAnalyser.Infrastructure.SqlServer.Resources;

// A page may be reused between the catalog query and DBCC PAGE.
internal sealed record PageOwnership(int FileId, int PageId, int ObjectId, int IndexId, long PartitionId)
{
    internal void Verify(IEnumerable<PageField> fields)
    {
        string? Header(string name) => fields.FirstOrDefault(f => f.Header && f.Field == name)?.Value.Trim();
        if (Header("m_pageId") != $"({FileId}:{PageId})" ||
            Header("Metadata: ObjectId") != $"{ObjectId}" ||
            Header("Metadata: IndexId") != $"{IndexId}" ||
            Header("Metadata: PartitionId") != $"{PartitionId}")
            throw new InvalidOperationException("DBCC returned a different or unrecognised page header. Records were withheld.");
    }
}
