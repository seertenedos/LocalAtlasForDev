namespace DbOversight.Infrastructure.Mongot;

/// <summary>Where mongot listens. Sharing its network namespace (service "net" in compose.yml) makes it loopback.</summary>
public sealed class MongotOptions
{
    public Uri HealthBaseAddress { get; set; } = new("http://localhost:8080");
    public Uri MetricsBaseAddress { get; set; } = new("http://localhost:9946");
}
