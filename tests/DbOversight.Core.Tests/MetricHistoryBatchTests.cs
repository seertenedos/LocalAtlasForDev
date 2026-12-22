using DbOversight.Core.Metrics;
using Microsoft.Extensions.Time.Testing;

namespace DbOversight.Core.Tests;

public class MetricHistoryBatchTests
{
    private static readonly DateTimeOffset T0 = new(2026, 12, 21, 0, 0, 0, TimeSpan.Zero);

    [Fact]
    public void RecordBatch_stamps_every_series_with_one_timestamp()
    {
        var clock = new FakeTimeProvider(T0);
        var h = new InMemoryMetricHistory(TimeSpan.FromHours(1), clock);
        h.RecordBatch([new("a", 1), new("b", 2)]);
        var a = Assert.Single(h.Query("a", T0));
        var b = Assert.Single(h.Query("b", T0));
        Assert.Equal(a.Timestamp, b.Timestamp);
        Assert.Equal(T0, a.Timestamp);
        Assert.Equal(2d, b.Value);
    }

    [Fact]
    public void RecordBatch_prunes_like_Record()
    {
        var clock = new FakeTimeProvider(T0);
        var h = new InMemoryMetricHistory(TimeSpan.FromMinutes(1), clock);
        h.RecordBatch([new("a", 1)]);
        clock.Advance(TimeSpan.FromMinutes(2));
        h.RecordBatch([new("a", 2)]);
        Assert.Equal([2d], h.Query("a", T0).Select(p => p.Value));
    }

    [Fact]
    public void RecordBatch_rejects_empty_series_name_and_records_nothing()
    {
        var h = new InMemoryMetricHistory(TimeSpan.FromHours(1), new FakeTimeProvider(T0));
        Assert.Throws<ArgumentException>(() => h.RecordBatch([new("a", 1), new("", 2)]));
        Assert.Empty(h.SeriesNames);
    }

    [Fact]
    public void RecordBatch_with_no_values_does_nothing()
    {
        var h = new InMemoryMetricHistory(TimeSpan.FromHours(1), new FakeTimeProvider(T0));
        h.RecordBatch([]);
        Assert.Empty(h.SeriesNames);
    }
}
