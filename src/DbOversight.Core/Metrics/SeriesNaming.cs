namespace DbOversight.Core.Metrics;

public static class SeriesNaming
{
    /// <summary>Stable key for a sample: name plus labels sorted by label name.</summary>
    public static string KeyFor(MetricSample sample)
    {
        if (sample.Labels.Count == 0)
        {
            return sample.Name;
        }
        var labels = sample.Labels.OrderBy(l => l.Key, StringComparer.Ordinal).Select(l => $"{l.Key}={l.Value}");
        return $"{sample.Name}{{{string.Join(',', labels)}}}";
    }

    /// <summary>Cumulative series: Prometheus counters plus histogram/summary _count, _sum and _bucket.</summary>
    public static bool IsCounter(string name) =>
        name.EndsWith("_total", StringComparison.Ordinal)
        || name.EndsWith("_count", StringComparison.Ordinal)
        || name.EndsWith("_sum", StringComparison.Ordinal)
        || name.EndsWith("_bucket", StringComparison.Ordinal);
}
