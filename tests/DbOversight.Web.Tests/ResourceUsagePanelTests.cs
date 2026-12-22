using Bunit;
using DbOversight.Core.Metrics;
using DbOversight.Core.Models;
using DbOversight.Core.Ports;
using DbOversight.Core.Resources;
using DbOversight.Core.Tests;
using DbOversight.Web.Components.Pages;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using MongoDB.Bson;

namespace DbOversight.Web.Tests;

public class ResourceUsagePanelTests : BunitContext
{

    private sealed class Mongot : IMongotClient
    {
        public string Text = "";
        public Task<MongotReadiness> GetReadinessAsync(CancellationToken ct) => Task.FromResult(MongotReadiness.Ready);
        public Task<IReadOnlyList<MetricSample>> GetMetricsAsync(CancellationToken ct) =>
            Task.FromResult(PrometheusTextParser.Parse(Text));
    }

    private readonly FakeMongoAdmin _admin = new();
    private readonly Mongot _mongot = new();
    private readonly ResourceUsageMonitor _monitor;

    public ResourceUsagePanelTests()
    {
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 12, 21, 7, 0, 0, TimeSpan.Zero));
        var history = new InMemoryMetricHistory(TimeSpan.FromHours(1), clock);
        _monitor = new ResourceUsageMonitor(_admin, _mongot, history, clock);
        Services.AddSingleton<TimeProvider>(clock);
        Services.AddSingleton<IMetricHistory>(history);
        Services.AddSingleton(_monitor);
    }

    private void Seed()
    {
        _admin.ServerStatus = BsonDocument.Parse("""
            { mem: { resident: 217 }, wiredTiger: { cache: { "bytes currently in the cache": 12582912, "maximum bytes configured": 536870912 } } }
            """);
        _admin.Collections["shop"] = [];
        _admin.DbStats["shop"] = BsonDocument.Parse("{ objects: 20000, dataSize: 2137780, storageSize: 1048576, indexSize: 524288 }");
        _mongot.Text = """
            mongot_system_process_residentMemory_bytes 683040768
            mongot_jvm_memory_used_bytes{area="heap",id="G1 Old Gen"} 69687648
            mongot_jvm_memory_max_bytes{area="heap",id="G1 Old Gen"} 536870912
            mongot_index_stats_indexSizeBytes{generationId_logString="a-f6-u0-a0",indexId_logString="a"} 1127428
            mongot_index_stats_numLuceneDocs{generationId_logString="a-f6-u0-a0",indexId_logString="a"} 20000
            """;
    }

    [Fact]
    public void Says_it_is_waiting_before_the_first_read()
    {
        var cut = Render<ResourceUsagePanel>();
        Assert.Contains("Waiting", cut.Find("#resources").TextContent);
    }

    [Fact]
    public async Task Shows_memory_and_disk_for_mongod_and_mongot_side_by_side()
    {
        Seed();
        await _monitor.CollectOnceAsync(default);

        var cut = Render<ResourceUsagePanel>();

        var rss = cut.Find("tr[data-row='resident']");
        Assert.Contains("217.0 MB", rss.TextContent);
        Assert.Contains("651.4 MB", rss.TextContent);
        var cache = cut.Find("tr[data-row='cache']");
        Assert.Contains("12.0 MB of 512.0 MB", cache.TextContent);
        Assert.Contains("66.5 MB of 512.0 MB", cache.TextContent);
        var disk = cut.Find("tr[data-row='on-disk']");
        Assert.Contains("1.5 MB", disk.TextContent);
        Assert.Contains("1.1 MB", disk.TextContent);
        Assert.Contains("shop", cut.Find("tr[data-database='shop']").TextContent);
    }

    [Fact]
    public async Task Shows_atlas_sizing_hints()
    {
        Seed();
        await _monitor.CollectOnceAsync(default);

        var cut = Render<ResourceUsagePanel>();

        var hints = cut.FindAll("#sizing-hints li");
        Assert.Equal(4, hints.Count);
        Assert.Contains(hints, h => h.TextContent.Contains("Search node storage"));
    }

    [Fact]
    public async Task Shows_why_a_side_is_missing()
    {
        Seed();
        _admin.Failure = new MongoAdminException(MongoAdminFailure.Unreachable, "no route to mongod");
        await _monitor.CollectOnceAsync(default);

        var cut = Render<ResourceUsagePanel>();

        Assert.Contains("no route to mongod", cut.Find("#resources .si-alert-warn").TextContent);
        Assert.Contains("651.4 MB", cut.Find("tr[data-row='resident']").TextContent);
    }

    [Fact]
    public async Task Charts_memory_and_disk_series()
    {
        Seed();
        await _monitor.CollectOnceAsync(default);

        var cut = Render<ResourceUsagePanel>();

        Assert.NotNull(cut.Find($"figure[data-series='{ResourceSeries.MongodResidentBytes}']"));
        Assert.NotNull(cut.Find($"figure[data-series='{ResourceSeries.MongotResidentBytes}']"));
        Assert.NotNull(cut.Find($"figure[data-series='{ResourceSeries.MongodOnDiskBytes}']"));
        Assert.NotNull(cut.Find($"figure[data-series='{ResourceSeries.MongotIndexBytes}']"));
    }
}
