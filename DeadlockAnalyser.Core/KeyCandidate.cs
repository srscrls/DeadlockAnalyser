namespace DeadlockAnalyser.Core;

// Keep the captured discriminator separate from the user-visible column values.
public sealed record KeyCandidate(string Value, string? Hash = null, bool NonUniqueClusteredKey = false)
{
    public string? Note => Hash == null ? null :
        (NonUniqueClusteredKey ? "Non-unique key · " : "") + $"Hash {Hash}";
}
