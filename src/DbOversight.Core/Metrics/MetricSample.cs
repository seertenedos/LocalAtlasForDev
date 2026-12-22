namespace DbOversight.Core.Metrics;

/// <summary>One parsed Prometheus sample.</summary>
public sealed record MetricSample(string Name, IReadOnlyDictionary<string, string> Labels, double Value);

/// <summary>One recorded point of a named series.</summary>
public readonly record struct MetricPoint(DateTimeOffset Timestamp, double Value);
