using LocalAtlas.Core.Metrics;

namespace LocalAtlas.Core.Tests;

public class SparklineTests
{
    private static readonly DateTimeOffset T0 = new(2026, 12, 21, 0, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Fewer_than_two_points_gives_empty_path()
        => Assert.Equal("", Sparkline.Path([new MetricPoint(T0, 1)], 100, 20));

    [Fact]
    public void Scales_time_to_width_and_value_to_inverted_height()
    {
        var pts = new[] { new MetricPoint(T0, 0), new MetricPoint(T0.AddSeconds(10), 10) };
        Assert.Equal("M0,20 L100,0", Sparkline.Path(pts, 100, 20));
    }

    [Fact]
    public void Flat_series_draws_a_mid_line_without_dividing_by_zero()
    {
        var pts = new[] { new MetricPoint(T0, 5), new MetricPoint(T0.AddSeconds(1), 5) };
        Assert.Equal("M0,10 L100,10", Sparkline.Path(pts, 100, 20));
    }

    [Fact]
    public void Fixed_range_is_honoured()
    {
        var pts = new[] { new MetricPoint(T0, 50), new MetricPoint(T0.AddSeconds(1), 50) };
        Assert.Equal("M0,10 L100,10", Sparkline.Path(pts, 100, 20, 0, 100));
    }

    [Fact]
    public void Non_finite_points_are_skipped()
    {
        var pts = new[]
        {
            new MetricPoint(T0, 0), new MetricPoint(T0.AddSeconds(5), double.NaN), new MetricPoint(T0.AddSeconds(10), 10)
        };
        Assert.Equal("M0,20 L100,0", Sparkline.Path(pts, 100, 20));
    }
}
