using DeadlockAnalyser.Core.Overview;
using DeadlockAnalyser.Core.Resources.Keys;

namespace DeadlockAnalyser.ViewModels.Resources;

public sealed class ResourcesViewModel(GraphDetails? graph)
{
    public ResourceGridRow[] Rows { get; } = graph?.Resources.Select(r => new ResourceGridRow(r)).ToArray() ?? [];
    public bool ShowNode => Rows.Any(r => r.Item.Resource.NodeId != null);
    public RequestDetails[] Requests { get; private set; } = [];
    public bool ShowEcid => Requests.Any(r => r.Participant?.Process.Ecid is not (null or "" or "0"));
    public bool ShowActivity => Requests.Any(r => !string.IsNullOrWhiteSpace(r.Activity));
    public bool ShowRequestType => Requests.Any(r => !string.IsNullOrWhiteSpace(r.Request.RequestType));

    public void Select(ResourceGridRow? row) => Requests = row?.Item.Requests ?? [];

    public void UpdateKeys(IReadOnlyDictionary<int, KeyCandidate> keys)
    {
        foreach (var row in Rows) row.UpdateKey(keys.GetValueOrDefault(row.Item.Number));
    }
}
