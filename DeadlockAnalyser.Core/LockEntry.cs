namespace DeadlockAnalyser.Core;

public sealed record LockEntry(int Number, ResourceDetails Resource, RequestDetails Link)
{
    private Resource Item => Resource.Resource;
    public string? KeyValue { get; init; }
    public bool IsCurrent { get; init; }
    public bool Exchange => Item.IsExchange;
    public bool Pending => Link.Role == "Waiter" || Link.Request.RequestType is "wait" or "convert";
    public string Mode => Exchange ? "EXCH" : Link.Request.Mode ?? "?";
    public string Name => Exchange ? $"Exchange · node {Item.NodeId ?? "?"}" :
        Item.ObjectName ?? Item.Id ?? Item.Type;
    public string DisplayName => LockRow.ShortName(Name);
    internal IReadOnlySet<RequestDetails>? Active { get; init; }
    public bool HasPage => Item.Type is "pagelock" or "ridlock" &&
        int.TryParse(Item.Attributes.GetValueOrDefault("fileid"), out int file) && file > 0 &&
        int.TryParse(Item.Attributes.GetValueOrDefault("pageid"), out int page) && page > 0;
    public string Location
    {
        get
        {
            if (Exchange) return $"{Item.WaitType} · {Link.Activity}";
            string kind = Item.Type switch
            {
                "pagelock" or "ridlock" when HasPage => $"Page {Item.Attributes.GetValueOrDefault("fileid", "?")}:{Item.Attributes.GetValueOrDefault("pageid", "?")}",
                "keylock" => "Key",
                "objectlock" => "Object",
                _ => Item.Type
            };
            return string.Join(" · ", new[] { kind, Item.IndexName, Link.Request.RequestType == "convert" ? "Conversion" : null }
                .Where(x => !string.IsNullOrWhiteSpace(x)));
        }
    }
    public string Reference => $"R{Number}";
    public string PeerSummary
    {
        get
        {
            if (Link.Role == "Owner" && Pending) return "Queued owner entry";
            if (!Pending) return "";
            var peers = Resource.Requests.Where(q => q.Role == "Owner" && (Active == null || Active.Contains(q)) && q.Request.ProcessId != Link.Request.ProcessId)
                .Select(q => (q.Participant == null ? q.Request.ProcessId : LockRow.Identity(q.Participant)) +
                    (q.Request.RequestType is "wait" or "convert" ? " (queued)" : "")).Distinct().ToArray();
            return peers.Length == 0 ? "" : "→ " + string.Join(", ", peers);
        }
    }
    public string Tooltip => $"{Item.Type} · {Item.Id}\n{Name}\n{Location}\n{Link.Role} · {Mode} {Link.Request.RequestType}";
}
