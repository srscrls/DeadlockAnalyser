namespace DeadlockAnalyser.Core.Resources.Keys;

// Keep the captured discriminator separate from the user-visible column values.
public sealed record KeyCandidate(string Value, string? Hash = null, bool NonUniqueClusteredKey = false,
    string? IndexColumns = null)
{
    public string? Note => Hash == null ? null :
        (NonUniqueClusteredKey ? "Non-unique key · " : "") + $"Hash {Hash}";
}
