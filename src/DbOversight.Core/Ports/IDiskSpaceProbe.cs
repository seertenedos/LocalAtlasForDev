using DbOversight.Core.Metrics;

namespace DbOversight.Core.Ports;

public interface IDiskSpaceProbe
{
    /// <summary>Usage of the filesystem holding the MongoDB data, or null when it cannot be read.</summary>
    Task<DiskUsage?> ReadAsync(CancellationToken ct);
}
