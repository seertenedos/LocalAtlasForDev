using DbOversight.Core.Metrics;

namespace DbOversight.Core.Tests;

public class ChartLayoutTests
{
    private static readonly DateTimeOffset T0 = new(2026, 12, 21, 0, 0, 0, TimeSpan.Zero);
    private static readonly TimeSpan Hour = TimeSpan.FromHours(1);

    private static MetricPoint P(double seconds, double value) => new(T0.AddSeconds(seconds), value);

    private static ChartLayout Build(MetricPoint[] points, double nowSeconds, ChartUnit unit = ChartUnit.Number, double? max = null) =>
        ChartLayout.Build([points], T0.AddSeconds(nowSeconds), Hour, 100, 20, unit, max);

    [Fact]
    public void Starts_at_the_first_point_when_there_is_less_history_than_the_range()
    {
        var chart = Build([P(0, 0), P(10, 10)], 10);
        Assert.Equal(T0, chart.From);
        Assert.Equal("M0,20 L0,20 L100,0", chart.Series[0].Path);
    }

    [Fact]
    public void Leaves_out_points_older_than_the_range()
    {
        var chart = Build([P(0, 900), P(5000, 1), P(5010, 2)], 5010);
        Assert.Equal([1.0, 2.0], chart.Series[0].Points.Select(p => p.Value));
        Assert.Equal(2, chart.Max);
    }

    [Fact]
    public void The_scale_starts_at_zero_so_a_flat_line_is_not_stretched()
        => Assert.Equal("M0,10 L0,10 L100,10", Build([P(0, 5), P(10, 5)], 10, max: 10).Series[0].Path);

    [Fact]
    public void Lines_share_one_scale()
    {
        var chart = ChartLayout.Build([[P(0, 10), P(10, 10)], [P(0, 5), P(10, 5)]], T0.AddSeconds(10), Hour, 100, 20);
        Assert.Equal("M0,0 L0,0 L100,0", chart.Series[0].Path);
        Assert.Equal("M0,10 L0,10 L100,10", chart.Series[1].Path);
    }

    [Theory]
    [InlineData(0, ChartUnit.Number, 1)]
    [InlineData(0.03, ChartUnit.Number, 0.03)]
    [InlineData(47, ChartUnit.Number, 50)]
    [InlineData(100, ChartUnit.Number, 100)]
    [InlineData(1024 * 1024 * 330.0, ChartUnit.Bytes, 1024 * 1024 * 400.0)]
    public void Without_a_limit_the_top_is_a_round_number(double highest, ChartUnit unit, double top)
        => Assert.Equal(top, Build([P(0, 0), P(10, highest)], 10, unit).Max, 6);

    [Fact]
    public void A_value_above_the_limit_still_fits()
        => Assert.Equal(200, Build([P(0, 0), P(10, 150)], 10, max: 100).Max);

    [Fact]
    public void The_line_breaks_where_nothing_was_recorded()
    {
        var path = Build([P(0, 0), P(10, 0), P(20, 0), P(90, 0), P(100, 0)], 100, max: 1).Series[0].Path;
        Assert.Equal("M0,20 L0,20 L10,20 L20,20 M90,20 L90,20 L100,20", path);
    }

    [Fact]
    public void Thinning_a_long_history_keeps_peaks_dips_and_the_newest_value()
    {
        var points = Enumerable.Range(0, 2000).Select(i => P(i, i switch { 777 => 50, 1200 => 0, 1999 => 7, _ => 10 })).ToArray();
        var line = Build(points, 1999).Series[0];
        Assert.InRange(line.Points.Count, 100, 300);
        Assert.Equal(50, line.Points.Max(p => p.Value));
        Assert.Equal(0, line.Points.Min(p => p.Value));
        Assert.Equal(7, line.Points[^1].Value);
        Assert.Equal(1, line.Path.Count(c => c == 'M'));
    }

    [Fact]
    public void A_short_outage_still_breaks_the_line_after_thinning()
    {
        var points = Enumerable.Range(0, 2160).Where(i => i is < 1000 or > 1005).Select(i => P(i * 10, 1)).ToArray();
        var chart = ChartLayout.Build([points], T0.AddSeconds(21590), TimeSpan.FromHours(6), 100, 20);
        Assert.True(chart.Series[0].Points.Count < 1000);
        Assert.Equal(2, chart.Series[0].Path.Count(c => c == 'M'));
    }

    [Fact]
    public void Thinned_lines_keep_the_same_moments_so_their_values_can_be_compared()
    {
        var random = new Random(1);
        MetricPoint[] Line() => Enumerable.Range(0, 2000).Select(i => P(i, random.Next(100))).ToArray();
        var chart = ChartLayout.Build([Line(), Line()], T0.AddSeconds(1999), Hour, 100, 20);
        Assert.Equal(chart.Series[0].Points.Select(p => p.Timestamp), chart.Series[1].Points.Select(p => p.Timestamp));
    }

    [Fact]
    public void An_old_value_is_not_the_current_one_once_readings_stop()
    {
        MetricPoint[] points = [P(0, 5), P(10, 5), P(20, 5)];
        Assert.Equal(5, Build(points, 40).Series[0].Current);
        Assert.Null(Build(points, 60).Series[0].Current);
        Assert.Null(Build([], 60).Series[0].Current);
    }

    [Fact]
    public void Ignores_values_that_are_not_numbers_and_says_when_there_is_too_little_to_draw()
    {
        Assert.True(Build([], 10).IsEmpty);
        Assert.True(Build([P(0, 1), P(5, double.NaN)], 10).IsEmpty);
        Assert.False(Build([P(0, 1), P(5, 1)], 10).IsEmpty);
    }

    [Theory]
    [InlineData(1536, ChartUnit.Bytes, "1.5 KB")]
    [InlineData(4.25, ChartUnit.Percent, "4.3%")]
    [InlineData(12345, ChartUnit.Number, "12,345")]
    [InlineData(0.128, ChartUnit.Number, "0.13")]
    public void Formats_by_unit(double value, ChartUnit unit, string text) => Assert.Equal(text, ChartLayout.Format(value, unit));
}
