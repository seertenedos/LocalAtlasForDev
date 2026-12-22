using DbOversight.Core.Metrics;
using Microsoft.Extensions.Time.Testing;

namespace DbOversight.Core.Tests;

public class MetricHistoryTests
{
    private static readonly DateTimeOffset T0 = new(2026, 12, 21, 0, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Returns_points_in_time_order()
    {
        var clock = new FakeTimeProvider(T0);
        var h = new InMemoryMetricHistory(TimeSpan.FromHours(6), clock);
        h.Record("cpu", 1);
        clock.Advance(TimeSpan.FromSeconds(10));
        h.Record("cpu", 2);
        Assert.Equal([1d, 2d], h.Query("cpu", T0).Select(p => p.Value));
    }

    [Fact]
    public void Series_are_independent_and_unknown_series_is_empty()
    {
        var h = new InMemoryMetricHistory(TimeSpan.FromHours(1), new FakeTimeProvider(T0));
        h.Record("a", 1);
        Assert.Empty(h.Query("b", T0));
        Assert.Single(h.Query("a", T0));
    }

    [Fact]
    public void Drops_points_older_than_retention()
    {
        var clock = new FakeTimeProvider(T0);
        var h = new InMemoryMetricHistory(TimeSpan.FromMinutes(1), clock);
        h.Record("a", 1);
        clock.Advance(TimeSpan.FromSeconds(61));
        h.Record("a", 2);
        Assert.Equal([2d], h.Query("a", T0).Select(p => p.Value));
    }

    [Fact]
    public void Query_filters_by_since()
    {
        var clock = new FakeTimeProvider(T0);
        var h = new InMemoryMetricHistory(TimeSpan.FromHours(1), clock);
        h.Record("a", 1);
        clock.Advance(TimeSpan.FromSeconds(30));
        h.Record("a", 2);
        Assert.Equal([2d], h.Query("a", T0.AddSeconds(10)).Select(p => p.Value));
    }

    [Fact]
    public void Lists_series_names()
    {
        var h = new InMemoryMetricHistory(TimeSpan.FromHours(1), new FakeTimeProvider(T0));
        h.Record("b", 1);
        h.Record("a", 1);
        Assert.Equal(["a", "b"], h.SeriesNames);
    }

    [Fact]
    public void Rejects_non_positive_retention()
        => Assert.Throws<ArgumentOutOfRangeException>(
            () => new InMemoryMetricHistory(TimeSpan.Zero, TimeProvider.System));

    [Fact]
    public void Is_safe_under_concurrent_writes()
    {
        var h = new InMemoryMetricHistory(TimeSpan.FromHours(1), TimeProvider.System);
        Parallel.For(0, 1000, i => h.Record("a", i));
        Assert.Equal(1000, h.Query("a", DateTimeOffset.MinValue).Count);
    }

    [Fact]
    public void Stale_series_are_pruned_on_read()
    {
        var clock = new FakeTimeProvider(T0);
        var h = new InMemoryMetricHistory(TimeSpan.FromMinutes(1), clock);
        h.Record("gone", 1);
        clock.Advance(TimeSpan.FromMinutes(2));
        Assert.Empty(h.Query("gone", DateTimeOffset.MinValue));
        Assert.Empty(h.SeriesNames);
    }
}
