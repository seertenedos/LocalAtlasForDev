using DbOversight.Core.Metrics;
using DbOversight.Core.Models;
using DbOversight.Core.Ports;
using DbOversight.Core.Search;
using Microsoft.Extensions.Time.Testing;

namespace DbOversight.Core.Tests;

public class MetricsCollectorTests
{
    private static readonly DateTimeOffset T0 = new(2026, 12, 21, 0, 0, 0, TimeSpan.Zero);

    private sealed class FakeMongot : IMongotClient
    {
        public MongotReadiness Readiness = MongotReadiness.Ready;
        public IReadOnlyList<MetricSample> Samples = [];
        public bool ThrowOnMetrics;
        public Task<MongotReadiness> GetReadinessAsync(CancellationToken ct) => Task.FromResult(Readiness);
        public Task<IReadOnlyList<MetricSample>> GetMetricsAsync(CancellationToken ct)
            => ThrowOnMetrics ? throw new HttpRequestException("down") : Task.FromResult(Samples);
    }

    private sealed class FakeDisk : IDiskSpaceProbe
    {
        public DiskUsage? Usage = new(100, 40);
        public Exception? Error;
        public Task<DiskUsage?> ReadAsync(CancellationToken ct) =>
            Error is null ? Task.FromResult(Usage) : Task.FromException<DiskUsage?>(Error);
    }

    private static MetricSample S(string n, double v, params (string, string)[] labels)
        => new(n, labels.ToDictionary(l => l.Item1, l => l.Item2), v);

    private static (MetricsCollector c, FakeMongot m, FakeDisk d, InMemoryMetricHistory h, FakeTimeProvider t) Make()
    {
        var t = new FakeTimeProvider(T0);
        var h = new InMemoryMetricHistory(TimeSpan.FromHours(1), t);
        var m = new FakeMongot();
        var d = new FakeDisk();
        return (new MetricsCollector(m, d, h, t), m, d, h, t);
    }

    private static double Last(IMetricHistory h, string s) => h.Query(s, T0.AddYears(-1)).Last().Value;

    [Fact]
    public async Task Records_readiness_as_one_or_zero()
    {
        var (c, m, _, h, _) = Make();
        await c.CollectOnceAsync(default);
        Assert.Equal(1, Last(h, MetricNames.MongotReady));
        m.Readiness = MongotReadiness.NotServing;
        await c.CollectOnceAsync(default);
        Assert.Equal(0, Last(h, MetricNames.MongotReady));
    }

    [Fact]
    public async Task Adds_up_the_heap_pools_and_shows_cpu_as_a_percentage()
    {
        var (c, m, _, h, _) = Make();
        m.Samples =
        [
            S("mongot_jvm_memory_used_bytes", 100, ("area", "heap"), ("id", "G1 Eden Space")),
            S("mongot_jvm_memory_used_bytes", 20, ("area", "heap"), ("id", "G1 Old Gen")),
            S("mongot_jvm_memory_used_bytes", 7, ("area", "nonheap"), ("id", "Metaspace")),
            S("mongot_process_cpu_usage", 0.25),
        ];
        await c.CollectOnceAsync(default);
        Assert.Equal(120, Last(h, MetricNames.MongotHeapUsedBytes));
        Assert.Equal(25, Last(h, MetricNames.MongotCpuPercent));
    }

    [Fact]
    public async Task Records_the_search_index_that_is_furthest_behind()
    {
        var (c, m, _, h, _) = Make();
        await c.CollectOnceAsync(default);
        Assert.Empty(h.Query(MetricNames.MongotLagMs, T0.AddYears(-1)));

        m.Samples =
        [
            S(SearchIndexMetrics.LagMetric, 40, ("indexId_logString", "a")),
            S(SearchIndexMetrics.LagMetric, 12_000, ("indexId_logString", "b")),
            // mongot reports NaN while an index is first built.
            S(SearchIndexMetrics.LagMetric, double.NaN, ("indexId_logString", "c")),
        ];
        await c.CollectOnceAsync(default);
        Assert.Equal(12_000, Last(h, MetricNames.MongotLagMs));
    }

    [Fact]
    public async Task An_index_being_rebuilt_is_not_behind_while_its_old_version_still_answers()
    {
        var (c, m, _, h, _) = Make();
        m.Samples =
        [
            S(SearchIndexMetrics.LagMetric, 30, ("indexId_logString", "a"), ("generationId_logString", "a-f6-u0-a0")),
            S(SearchIndexMetrics.LagMetric, 60_000, ("indexId_logString", "a"), ("generationId_logString", "a-f6-u1-a0")),
        ];
        await c.CollectOnceAsync(default);
        Assert.Equal(30, Last(h, MetricNames.MongotLagMs));
    }

    [Fact]
    public async Task Records_disk_free_bytes_and_used_percent()
    {
        var (c, _, _, h, _) = Make();
        await c.CollectOnceAsync(default);
        Assert.Equal(40, Last(h, MetricNames.DiskFreeBytes));
        Assert.Equal(60, Last(h, MetricNames.DiskUsedPercent));
    }

    [Fact]
    public async Task Unavailable_disk_records_nothing_for_disk()
    {
        var (c, _, d, h, _) = Make();
        d.Usage = null;
        await c.CollectOnceAsync(default);
        Assert.Empty(h.Query(MetricNames.DiskFreeBytes, T0.AddYears(-1)));
    }

    [Fact]
    public async Task Gauges_are_recorded_directly_and_counters_as_rates()
    {
        var (c, m, _, h, t) = Make();
        m.Samples = [S("jvm_memory_used_bytes", 100, ("area", "heap")), S("requests_total", 0)];
        await c.CollectOnceAsync(default);
        t.Advance(TimeSpan.FromSeconds(10));
        m.Samples = [S("jvm_memory_used_bytes", 120, ("area", "heap")), S("requests_total", 50)];
        await c.CollectOnceAsync(default);

        Assert.Equal(120, Last(h, "mongot:jvm_memory_used_bytes{area=heap}"));
        Assert.Equal(5.0, Last(h, "mongot:requests_total/s"));
    }

    [Fact]
    public async Task First_counter_sample_records_no_rate()
    {
        var (c, m, _, h, _) = Make();
        m.Samples = [S("requests_total", 7)];
        await c.CollectOnceAsync(default);
        Assert.Empty(h.Query("mongot:requests_total/s", T0.AddYears(-1)));
    }

    [Fact]
    public async Task Non_finite_gauges_are_skipped()
    {
        var (c, m, _, h, _) = Make();
        m.Samples = [S("g", double.NaN)];
        await c.CollectOnceAsync(default);
        Assert.Empty(h.Query("mongot:g", T0.AddYears(-1)));
    }

    [Fact]
    public async Task Metrics_failure_is_swallowed_and_readiness_and_disk_still_recorded()
    {
        var (c, m, _, h, _) = Make();
        m.ThrowOnMetrics = true;
        await c.CollectOnceAsync(default);
        Assert.Equal(1, Last(h, MetricNames.MongotReady));
        Assert.Equal(40, Last(h, MetricNames.DiskFreeBytes));
    }

    [Fact]
    public async Task Metrics_are_skipped_when_mongot_is_unreachable()
    {
        var (c, m, _, h, _) = Make();
        m.Readiness = MongotReadiness.Unreachable;
        m.Samples = [S("g", 1)];
        await c.CollectOnceAsync(default);
        Assert.Empty(h.Query("mongot:g", T0.AddYears(-1)));
        Assert.Equal(0, Last(h, MetricNames.MongotReady));
    }

    [Fact]
    public async Task Series_count_is_capped()
    {
        var (c, m, _, h, _) = Make();
        m.Samples = Enumerable.Range(0, MetricsCollector.MaxMongotSeries + 50).Select(i => S($"g{i}", i)).ToArray();
        await c.CollectOnceAsync(default);
        var mongotSeries = h.SeriesNames.Count(n => n.StartsWith("mongot:", StringComparison.Ordinal) && n != MetricNames.MongotReady);
        Assert.Equal(MetricsCollector.MaxMongotSeries, mongotSeries);
    }

    [Fact]
    public void Priority_names_use_the_prefix_a_live_mongot_exposes()
    {
        Assert.All(MetricsCollector.PriorityNames, n => Assert.StartsWith("mongot_", n, StringComparison.Ordinal));
    }

    [Fact]
    public async Task Priority_series_survive_the_cap_even_when_listed_last()
    {
        var (c, m, _, h, _) = Make();
        m.Samples = Enumerable.Range(0, MetricsCollector.MaxMongotSeries + 50).Select(i => S($"g{i}", i))
            .Append(S("mongot_process_cpu_usage", 0.5)).ToArray();
        await c.CollectOnceAsync(default);
        Assert.Single(h.Query("mongot:mongot_process_cpu_usage", T0.AddYears(-1)));
    }

    [Fact]
    public async Task Admitted_series_keep_recording_after_order_changes()
    {
        var (c, m, _, h, t) = Make();
        m.Samples = [S("a", 1)];
        await c.CollectOnceAsync(default);
        m.Samples = Enumerable.Range(0, MetricsCollector.MaxMongotSeries).Select(i => S($"x{i}", i)).Append(S("a", 2)).ToArray();
        t.Advance(TimeSpan.FromSeconds(1));
        await c.CollectOnceAsync(default);
        Assert.Equal(2, h.Query("mongot:a", T0.AddYears(-1)).Count);
    }

    [Fact]
    public async Task Counter_reset_records_a_rate_from_the_new_value()
    {
        var (c, m, _, h, t) = Make();
        m.Samples = [S("r_total", 1000)];
        await c.CollectOnceAsync(default);
        t.Advance(TimeSpan.FromSeconds(10));
        m.Samples = [S("r_total", 20)];
        await c.CollectOnceAsync(default);
        Assert.Equal(2.0, Last(h, "mongot:r_total/s"));
    }

    [Fact]
    public async Task Latest_snapshot_reflects_last_collection()
    {
        var (c, m, _, _, t) = Make();
        Assert.Null(c.Latest);
        m.Readiness = MongotReadiness.NotServing;
        await c.CollectOnceAsync(default);
        Assert.Equal(MongotReadiness.NotServing, c.Latest!.Readiness);
        Assert.Equal(DiskStatus.Ok, c.Latest.Disk!.Status);
        Assert.Equal(T0, c.Latest.At);
    }

    [Fact]
    public async Task A_down_mongod_does_not_freeze_the_snapshot()
    {
        var (c, m, d, _, _) = Make();
        await c.CollectOnceAsync(default);
        d.Error = new TimeoutException("mongod is down");
        m.Readiness = MongotReadiness.Unreachable;

        await c.CollectOnceAsync(default);

        Assert.Equal(MongotReadiness.Unreachable, c.Latest!.Readiness);
        Assert.Null(c.Latest.Disk);
    }
}
