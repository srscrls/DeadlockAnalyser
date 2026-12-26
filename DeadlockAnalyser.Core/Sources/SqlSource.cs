namespace DeadlockAnalyser.Core.Sources;

// A null definition explicitly selects the original capture even if an automatic lookup succeeds later.
public sealed record SqlSource(string Kind, string? Definition, string Detail)
{
    public static SqlSource Captured { get; } = new("Captured SQL", null, "Deadlock XML");
}
