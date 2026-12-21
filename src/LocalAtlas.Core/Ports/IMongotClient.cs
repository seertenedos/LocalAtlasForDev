using LocalAtlas.Core.Metrics;

namespace LocalAtlas.Core.Ports;

/// <summary>mongot HTTP endpoints: /ready (8080) and Prometheus metrics (9946).</summary>
public interface IMongotClient
{
    /// <summary>True when /ready reports serving. /health is not enough; see spike/README.md.</summary>
    Task<bool> IsReadyAsync(CancellationToken ct);
    Task<IReadOnlyList<MetricSample>> GetMetricsAsync(CancellationToken ct);
}
