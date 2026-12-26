namespace DeadlockAnalyser.Core.Models;

public record Participant(string Id, string? Spid, string? Host, string? Application,
    string? InputBuffer, Frame[] Frames)
{
    public IReadOnlyDictionary<string, string> Attributes { get; init; } = new Dictionary<string, string>();
    public string? Ecid => Attributes.GetValueOrDefault("ecid");
}
