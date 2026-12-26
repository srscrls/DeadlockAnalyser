using DeadlockAnalyser.Core.Models;

namespace DeadlockAnalyser.Core.Overview;

public record ResourceDetails(Resource Resource, RequestDetails[] Requests)
{
    public int Number { get; init; }
    public string? Rid { get; init; }
    public string? KeyHash { get; init; }
    public string? Table { get; init; }
    public string? Schema { get; init; }
    public string? Database { get; init; }
    public string? ObjectTitle => Table ?? Target;
    public string ObjectContext => string.Join("   ·   ", new[]
    {
        string.IsNullOrWhiteSpace(Database) ? null : $"Database  {Database}",
        string.IsNullOrWhiteSpace(Schema) ? null : $"Schema  {Schema}"
    }.OfType<string>());
    public string? KeyLabel(string? value) => KeyHash == null ? null : value ?? $"Hash  {KeyHash}";
    public bool HasPage => Resource.Type is "pagelock" or "ridlock" &&
        int.TryParse(Resource.Attributes.GetValueOrDefault("fileid"), out int file) && file > 0 &&
        int.TryParse(Resource.Attributes.GetValueOrDefault("pageid"), out int page) && page > 0;
    public bool CanOpen => KeyHash != null || HasPage;
    public string Label => $"R{Number} · " + (Resource.Type switch
    {
        "keylock" => "Key lock",
        "pagelock" when HasPage => $"Page {Resource.Attributes["fileid"]}:{Resource.Attributes["pageid"]}",
        "ridlock" when Rid != null => $"RID {Rid}",
        "ridlock" when HasPage => $"RID {Resource.Attributes["fileid"]}:{Resource.Attributes["pageid"]}",
        _ => Resource.Type
    });

    public string? Target => Resource.IsExchange ? Resource.WaitType : Resource.ObjectName;
    public string? Detail => Resource.IsExchange ? Resource.Attributes.GetValueOrDefault("waiterType") : Resource.IndexName;
    public string? Mode => Resource.Attributes.GetValueOrDefault("mode");
}
