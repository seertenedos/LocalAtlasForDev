using LocalAtlas.Core.Metrics;
using LocalAtlas.Core.Models;
using LocalAtlas.Core.Ports;
using Microsoft.Extensions.Time.Testing;

namespace LocalAtlas.Core.Tests;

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
        public Task<DiskUsage?> ReadAsync(CancellationToken ct) => Task.FromResult(Usage);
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
}
