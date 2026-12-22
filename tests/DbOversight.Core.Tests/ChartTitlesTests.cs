using DbOversight.Core.Metrics;

namespace DbOversight.Core.Tests;

public class ChartTitlesTests
{
    // Keys exactly as the Overview recorded them from a live mongot 1.80 (CI screenshot, 2026-12-21).
    [Theory]
    [InlineData("mongot:mongot_jvm_memory_used_bytes{Scope=jvm,area=heap,id=G1 Eden Space}", "mongot heap: G1 Eden Space")]
    [InlineData("mongot:mongot_jvm_memory_used_bytes{Scope=jvm,area=nonheap,id=Metaspace}", "mongot non-heap: Metaspace")]
    [InlineData("mongot:mongot_process_cpu_usage{Scope=jvm}", "mongot CPU")]
    [InlineData("mongot:mongot_system_load_average_1m{Scope=jvm}", "Load average (1 min)")]
    [InlineData("mongot:mongot_jvm_gc_pause_seconds_count{Scope=jvm,action=end of minor GC,cause=G1 Evacuation Pause,gc=G1 Young Generation}/s",
        "mongot GC pauses/s: minor, G1 Evacuation Pause")]
    [InlineData("mongot:mongot_jvm_gc_pause_seconds_count{Scope=jvm,action=end of major GC,cause=Metadata GC Threshold,gc=G1 Old Generation}/s",
        "mongot GC pauses/s: major, Metadata GC Threshold")]
    // Pre-1.80 names without the prefix still read well.
    [InlineData("mongot:jvm_memory_used_bytes{area=heap,id=G1 Old Gen}", "mongot heap: G1 Old Gen")]
    public void Known_series_get_short_readable_titles(string key, string expected)
    {
        Assert.Equal(expected, ChartTitles.For(key));
    }

    [Theory]
    [InlineData("mongot:mongot_some_new_gauge{Scope=jvm,kind=a}", "some new gauge: a")]
    [InlineData("mongot:mongot_requests_total/s", "requests total/s")]
    [InlineData("disk:used_percent", "disk:used_percent")]
    public void Unknown_series_drop_prefixes_and_label_names(string key, string expected)
    {
        Assert.Equal(expected, ChartTitles.For(key));
    }
}
