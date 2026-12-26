namespace DeadlockAnalyser.Core.Analysis;

internal static class PatternDetector
{
    public static DeadlockPattern Detect(CycleFacts facts)
    {
        if (facts.Exchange != null)
            return facts.Path.Any(s => !s.Resource.Resource.IsExchange)
                ? DeadlockPattern.MixedExchange : DeadlockPattern.ParallelExchange;
        // A queued owner is not proof of a grant. Suppress inferred lookup and ordering advice.
        if (facts.Queued) return ConversionOrQueue(facts);

        // Conversions can also be secondary evidence in a lookup or opposite key cycle.
        if (IsLookup(facts))
            return facts.Read!.Resource.Resource.Type == "ridlock"
                ? DeadlockPattern.HeapLookup : DeadlockPattern.BookmarkLookup;
        if (facts.Conversion != null && !facts.TwoKeys) return ConversionOrQueue(facts);
        if (facts.Page != null) return DeadlockPattern.PageLock;
        if (facts.Path.Any(s => IsRange(s.Owner.Request.Mode) || IsRange(s.Waiter.Request.Mode)))
            return DeadlockPattern.KeyRange;
        if (facts.TwoKeys) return DeadlockPattern.OppositeKeys;
        return facts.Resources.Length == 2 && facts.Path.Length == 2 &&
            facts.Resources.All(r => r.Resource.Type.EndsWith("lock"))
            ? DeadlockPattern.OppositeResources : DeadlockPattern.CircularWait;
    }

    private static bool IsRange(string? mode) => mode?.StartsWith("Range") == true;

    private static DeadlockPattern ConversionOrQueue(CycleFacts facts) =>
        facts.Conversion?.Resource.Resource.Type switch
        {
            null => DeadlockPattern.QueuedLock,
            "pagelock" => DeadlockPattern.PageConversion,
            _ => DeadlockPattern.Conversion
        };

    private static bool IsLookup(CycleFacts facts)
    {
        var read = facts.Read;
        var access = facts.Access;
        return facts.Path.Length == 2 && facts.SameTable && read != null && access != null &&
            read.Waiter.Participant == access.Owner.Participant && access.Resource.Resource.IndexName != null &&
            (read.Resource.Resource.Type == "ridlock" || read.Resource.Resource.Type == "keylock" &&
            read.Resource.Resource.IndexName != null && read.Resource.Resource.IndexName != access.Resource.Resource.IndexName) &&
            read.Waiter.Participant!.Preview.StartsWith("SELECT", StringComparison.OrdinalIgnoreCase);
    }
}
