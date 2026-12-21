namespace LocalAtlas.Infrastructure.Mongot;

/// <summary>Where mongot listens. With network_mode service:mongod it is loopback.</summary>
public sealed class MongotOptions
{
    public Uri HealthBaseAddress { get; set; } = new("http://localhost:8080");
    public Uri MetricsBaseAddress { get; set; } = new("http://localhost:9946");
}
