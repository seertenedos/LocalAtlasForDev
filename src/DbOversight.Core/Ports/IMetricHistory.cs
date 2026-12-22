using DbOversight.Core.Metrics;

namespace DbOversight.Core.Ports;

/// <summary>Short-lived metric history. Kept out of the monitored database on purpose.</summary>
public interface IMetricHistory
{
    IReadOnlyCollection<string> SeriesNames { get; }
    void Record(string series, double value);

    /// <summary>Records one poll's values under a single timestamp, so series line up when charted or divided.</summary>
    void RecordBatch(IEnumerable<KeyValuePair<string, double>> values);

    IReadOnlyList<MetricPoint> Query(string series, DateTimeOffset since);
}
