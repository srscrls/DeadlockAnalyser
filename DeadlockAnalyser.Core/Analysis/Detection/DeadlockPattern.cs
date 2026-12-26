namespace DeadlockAnalyser.Core.Analysis;

internal enum DeadlockPattern
{
    ParallelExchange,
    MixedExchange,
    QueuedLock,
    Conversion,
    PageConversion,
    BookmarkLookup,
    HeapLookup,
    PageLock,
    KeyRange,
    OppositeKeys,
    OppositeResources,
    CircularWait
}
