namespace DeadlockAnalyser.Core;

public record ResourceDetails(Resource Resource, RequestDetails[] Requests)
{
    public string? Target => Resource.IsExchange ? Resource.WaitType : Resource.ObjectName;
    public string? Detail => Resource.IsExchange ? Resource.Attributes.GetValueOrDefault("waiterType") : Resource.IndexName;
    public string? Mode => Resource.Attributes.GetValueOrDefault("mode");
}
