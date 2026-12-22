namespace DbOversight.Infrastructure.Metrics;

public sealed class MetricsOptions
{
    public TimeSpan PollInterval { get; set; } = TimeSpan.FromSeconds(10);

    /// <summary>Path on the filesystem that holds the MongoDB data volume (mounted read-only into the app container).</summary>
    public string DataPath { get; set; } = "/data/db";
}
