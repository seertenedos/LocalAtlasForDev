using DbOversight.Core.Metrics;
using DbOversight.Core.Search;

namespace DbOversight.Core.Tests.Search;

public class SearchIndexMetricsTests
{
    // Trimmed from mongot 1.80.0 output recorded in the compose spike (GitHub Actions, 21 Dec 2026).
    private const string Fixture = """
        # TYPE mongot_index_stats_indexSizeBytes gauge
        mongot_index_stats_indexSizeBytes{generationId_logString="6b28a89959eef91a24011995-f6-u0-a0",indexFeatureVersion="4",indexId_logString="6b28a89959eef91a24011995",numPartitions="1"} 53938.0
        mongot_index_stats_indexSizeBytes{generationId_logString="6b28a8b859eef91a24011998-f6-u0-a0",indexFeatureVersion="4",indexId_logString="6b28a8b859eef91a24011998",numPartitions="1"} 11100.0
        mongot_index_stats_numLuceneDocs{generationId_logString="6b28a89959eef91a24011995-f6-u0-a0",indexFeatureVersion="4",indexId_logString="6b28a89959eef91a24011995",numPartitions="1"} 500.0
        mongot_index_stats_numLuceneDocs{generationId_logString="6b28a8b859eef91a24011998-f6-u0-a0",indexFeatureVersion="4",indexId_logString="6b28a8b859eef91a24011998",numPartitions="1"} 50.0
        mongot_index_stats_indexing_replicationLagMs{generationId_logString="6b28a89959eef91a24011995-f6-u0-a0",indexId_logString="6b28a89959eef91a24011995",indexType="search"} 0.0
        mongot_index_stats_indexing_replicationLagMs{generationId_logString="6b28a8b859eef91a24011998-f6-u0-a0",indexId_logString="6b28a8b859eef91a24011998",indexType="vector_search"} 1250.0
        mongot_configManager_autoEmbeddingReplicationPaused 0.0
        """;

    [Fact]
    public void Maps_size_documents_and_lag_by_index_id()
    {
        var m = SearchIndexMetrics.FromSamples(PrometheusTextParser.Parse(Fixture));
        Assert.Equal(2, m.Count);
        Assert.Equal(new IndexMetrics(53938, 500, 0), m["6b28a89959eef91a24011995"]);
        Assert.Equal(new IndexMetrics(11100, 50, 1250), m["6b28a8b859eef91a24011998"]);
    }

    [Fact]
    public void Missing_metrics_stay_null()
    {
        var m = SearchIndexMetrics.FromSamples(PrometheusTextParser.Parse(
            """mongot_index_stats_numLuceneDocs{generationId_logString="a-f6-u0-a0",indexId_logString="a"} 7"""));
        Assert.Equal(new IndexMetrics(null, 7, null), m["a"]);
    }

    [Fact]
    public void Uses_the_newest_generation_after_an_index_is_updated()
    {
        const string text = """
            mongot_index_stats_numLuceneDocs{generationId_logString="a-f6-u0-a0",indexId_logString="a"} 500
            mongot_index_stats_numLuceneDocs{generationId_logString="a-f6-u10-a0",indexId_logString="a"} 20
            mongot_index_stats_numLuceneDocs{generationId_logString="a-f6-u2-a0",indexId_logString="a"} 400
            """;
        Assert.Equal(20, SearchIndexMetrics.FromSamples(PrometheusTextParser.Parse(text))["a"].Documents);
    }

    [Fact]
    public void Ties_on_user_version_are_broken_by_attempt_number()
    {
        const string text = """
            mongot_index_stats_numLuceneDocs{generationId_logString="a-f6-u3-a1",indexId_logString="a"} 30
            mongot_index_stats_numLuceneDocs{generationId_logString="a-f6-u3-a0",indexId_logString="a"} 10
            """;
        Assert.Equal(30, SearchIndexMetrics.FromSamples(PrometheusTextParser.Parse(text))["a"].Documents);
    }

    [Fact]
    public void Samples_without_an_index_id_are_ignored()
    {
        var m = SearchIndexMetrics.FromSamples(PrometheusTextParser.Parse("mongot_index_stats_numLuceneDocs 7"));
        Assert.Empty(m);
    }
}
