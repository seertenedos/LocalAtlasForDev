using DbOversight.Core.Metrics;
using DbOversight.Core.Models;

namespace DbOversight.Core.Ports;

/// <summary>mongot HTTP endpoints: /ready (8080) and Prometheus metrics (9946).</summary>
public interface IMongotClient
{
    /// <summary>Uses /ready, not /health (which says SERVING even when no index can build; see spike/README.md).</summary>
    Task<MongotReadiness> GetReadinessAsync(CancellationToken ct);
    Task<IReadOnlyList<MetricSample>> GetMetricsAsync(CancellationToken ct);
}
