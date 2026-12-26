namespace DeadlockAnalyser.Core.Models;

public record Resource(string Type, string? Id, string? ObjectName, string? IndexName,
    LockRequest[] Owners, LockRequest[] Waiters)
{
    public IReadOnlyDictionary<string, string> Attributes { get; init; } = new Dictionary<string, string>();
    public bool IsExchange => Type == "exchangeEvent";
    public string? WaitType => Attributes.GetValueOrDefault("WaitType") ?? Attributes.GetValueOrDefault("waitType");
    public string? NodeId => Attributes.GetValueOrDefault("nodeId");
}
