using System.Globalization;
using System.Text.RegularExpressions;
using LocalAtlas.Core.Metrics;

namespace LocalAtlas.Core.Search;

/// <summary>Per-index figures from mongot's Prometheus endpoint. Null when mongot did not report one.</summary>
public sealed record IndexMetrics(double? SizeBytes, double? Documents, double? ReplicationLagMs);

/// <summary>
/// Picks the per-index gauges out of mongot's metrics. mongot 1.80 labels them with indexId_logString,
/// which equals the "id" $listSearchIndexes returns, and generationId_logString, which changes each
/// time the definition is updated (the "-uN-" part counts up).
/// </summary>
public static partial class SearchIndexMetrics
{
    public const string SizeMetric = "mongot_index_stats_indexSizeBytes";
    public const string DocumentsMetric = "mongot_index_stats_numLuceneDocs";
    public const string LagMetric = "mongot_index_stats_indexing_replicationLagMs";
    private const string IndexIdLabel = "indexId_logString";
    private const string GenerationLabel = "generationId_logString";

    public static IReadOnlyDictionary<string, IndexMetrics> FromSamples(IEnumerable<MetricSample> samples)
    {
        ArgumentNullException.ThrowIfNull(samples);
        var relevant = samples
            .Where(s => s.Name is SizeMetric or DocumentsMetric or LagMetric && s.Labels.ContainsKey(IndexIdLabel))
            .ToList();

        var result = new Dictionary<string, IndexMetrics>(StringComparer.Ordinal);
        foreach (var byIndex in relevant.GroupBy(s => s.Labels[IndexIdLabel], StringComparer.Ordinal))
        {
            result[byIndex.Key] = new IndexMetrics(
                Newest(byIndex, SizeMetric),
                Newest(byIndex, DocumentsMetric),
                Newest(byIndex, LagMetric));
        }
        return result;
    }

    private static double? Newest(IEnumerable<MetricSample> samples, string name) =>
        samples.Where(s => s.Name == name)
            .OrderByDescending(s => GenerationNumber(s))
            .Select(s => (double?)s.Value)
            .FirstOrDefault();

    private static long GenerationNumber(MetricSample s)
    {
        if (!s.Labels.TryGetValue(GenerationLabel, out var generation))
        {
            return -1;
        }
        var m = UserVersion().Match(generation);
        return m.Success ? long.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture) : -1;
    }

    [GeneratedRegex(@"-u(\d+)-")]
    private static partial Regex UserVersion();
}
