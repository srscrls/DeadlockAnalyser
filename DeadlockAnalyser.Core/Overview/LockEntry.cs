using DeadlockAnalyser.Core.Sql;
using DeadlockAnalyser.Core.Models;
using DeadlockAnalyser.Core.Resources.Keys;

namespace DeadlockAnalyser.Core.Overview;

public sealed record LockEntry(int Number, ResourceDetails Resource, RequestDetails Link)
{
    private Resource Item => Resource.Resource;
    public KeyCandidate? Candidate { get; init; }
    public string? KeyValue => Candidate?.Value;
    public bool IsCurrent { get; init; }
    public bool Exchange => Item.IsExchange;
    public bool Pending => Link.Role == "Waiter" || Link.Request.RequestType is "wait" or "convert";
    public string Mode => Exchange ? "EXCH" : Link.Request.Mode ?? "?";
    public string Name => Exchange ? $"Exchange · node {Item.NodeId ?? "?"}" :
        Item.ObjectName ?? Item.Id ?? Item.Type;
    public string DisplayName => LockRow.ShortName(Name);
    internal IReadOnlySet<RequestDetails>? Active { get; init; }
    public bool HasPage => Resource.HasPage;
    private string PageAddress => $"{Item.Attributes["fileid"]}:{Item.Attributes["pageid"]}";
    private string ObjectLabel => Item.ObjectName is { Length: > 0 } name
        ? SqlObjectName.ShortLabel(name)
        : Name;
    private string KeyLabel => !string.IsNullOrWhiteSpace(KeyValue) ? KeyValue :
        !string.IsNullOrWhiteSpace(Item.Id) ? Item.Id : ObjectLabel;
    private string InspectionResource => Item.Type switch
    {
        "pagelock" => $"Page Lock ({(HasPage ? PageAddress : ObjectLabel)})",
        "ridlock" => $"RID Lock ({Resource.Rid ?? (HasPage ? PageAddress : ObjectLabel)})",
        "keylock" => $"Key Lock ({KeyLabel})",
        "objectlock" => $"Table Lock ({ObjectLabel})",
        "exchangeEvent" => Name,
        _ => $"{Item.Type} ({DisplayName})"
    };
    public string InspectionTitle => $"{Reference} {InspectionResource} - {(Pending ? "Requested" : "Held")} - {Mode}";

    public string Location
    {
        get
        {
            if (Exchange) return $"{Item.WaitType} · {Link.Activity}";
            string kind = Item.Type switch
            {
                "ridlock" when Resource.Rid != null => $"RID {Resource.Rid}",
                "pagelock" or "ridlock" when HasPage => $"Page {PageAddress}",
                "keylock" => string.IsNullOrWhiteSpace(Item.Id) ? "Key" : $"Key · {Item.Id}",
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
