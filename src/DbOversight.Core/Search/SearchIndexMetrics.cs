using System.Globalization;
using System.Text.RegularExpressions;
using DbOversight.Core.Metrics;

namespace DbOversight.Core.Search;

/// <summary>Per-index figures from mongot's Prometheus endpoint. Null when mongot did not report one.</summary>
public sealed record IndexMetrics(double? SizeBytes, double? Documents, double? ReplicationLagMs);

/// <summary>
/// Picks the per-index gauges out of mongot's metrics. mongot 1.80 labels them with indexId_logString,
/// which equals the "id" $listSearchIndexes returns, and generationId_logString, which changes each
/// time the definition is updated (the "-uN-" part counts up; "-aN" counts build attempts). During a
/// rebuild the newest generation is the staged build, so its figures are shown.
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

    /// <summary>
    /// The lag of the index furthest behind. An index being rebuilt has two generations, and the one that is up to
    /// date still answers searches, so the smaller lag counts. mongot reports NaN until a first build is done.
    /// </summary>
    public static double? FurthestBehindMs(IEnumerable<MetricSample> samples)
    {
        ArgumentNullException.ThrowIfNull(samples);
        return samples
            .Where(s => s.Name == LagMetric && s.Labels.ContainsKey(IndexIdLabel) && double.IsFinite(s.Value))
            .GroupBy(s => s.Labels[IndexIdLabel], StringComparer.Ordinal)
            .Max(g => (double?)g.Min(s => s.Value));
    }

    private static double? Newest(IEnumerable<MetricSample> samples, string name) =>
        samples.Where(s => s.Name == name)
            .OrderByDescending(s => GenerationNumber(s))
            .Select(s => (double?)s.Value)
            .FirstOrDefault();

    /// <summary>(user version, attempt) from "&lt;id&gt;-f&lt;format&gt;-u&lt;user&gt;-a&lt;attempt&gt;"; (-1, -1) when absent.</summary>
    private static (long User, long Attempt) GenerationNumber(MetricSample s)
    {
        if (!s.Labels.TryGetValue(GenerationLabel, out var generation))
        {
            return (-1, -1);
        }
        var m = Generation().Match(generation);
        if (!m.Success)
        {
            return (-1, -1);
        }
        var attempt = m.Groups[2].Success ? long.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture) : 0;
        return (long.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture), attempt);
    }

    [GeneratedRegex(@"-u(\d+)(?:-a(\d+))?")]
    private static partial Regex Generation();
}
