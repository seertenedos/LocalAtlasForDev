using DbOversight.Core.Metrics;

namespace DbOversight.Core.Tests;

public class SeriesNamingTests
{
    [Fact]
    public void Unlabelled_sample_uses_plain_name()
        => Assert.Equal("up", SeriesNaming.KeyFor(new MetricSample("up", new Dictionary<string, string>(), 1)));

    [Fact]
    public void Labels_are_sorted_so_the_key_is_stable()
    {
        var a = new MetricSample("m", new Dictionary<string, string> { ["b"] = "2", ["a"] = "1" }, 0);
        var b = new MetricSample("m", new Dictionary<string, string> { ["a"] = "1", ["b"] = "2" }, 0);
        Assert.Equal("m{a=1,b=2}", SeriesNaming.KeyFor(a));
        Assert.Equal(SeriesNaming.KeyFor(a), SeriesNaming.KeyFor(b));
    }

    [Theory]
    [InlineData("requests_total", true)]
    [InlineData("jvm_memory_used_bytes", false)]
    [InlineData("x_total_count", true)]
    [InlineData("gc_pause_seconds_sum", true)]
    [InlineData("jvm_threads_live", false)]
    public void Counters_are_recognised_by_total_suffix(string name, bool expected)
        => Assert.Equal(expected, SeriesNaming.IsCounter(name));
}
