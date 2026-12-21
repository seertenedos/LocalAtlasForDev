using LocalAtlas.Core.Metrics;

namespace LocalAtlas.Core.Ports;

/// <summary>Short-lived metric history. Kept out of the monitored database on purpose.</summary>
public interface IMetricHistory
{
    IReadOnlyCollection<string> SeriesNames { get; }
    void Record(string series, double value);
    IReadOnlyList<MetricPoint> Query(string series, DateTimeOffset since);
}
