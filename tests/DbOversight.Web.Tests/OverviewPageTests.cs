using Bunit;
using DbOversight.Core.Health;
using DbOversight.Core.Metrics;
using DbOversight.Core.Models;
using DbOversight.Core.Ports;
using DbOversight.Core.Queries;
using DbOversight.Core.Resources;
using DbOversight.Core.Setup;
using DbOversight.Core.Tests;
using DbOversight.Web.Components.Pages;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using MongoDB.Bson;

namespace DbOversight.Web.Tests;

public class OverviewPageTests : BunitContext
{
    private sealed class Mongot : IMongotClient
    {
        public MongotReadiness Readiness = MongotReadiness.Ready;
        public Task<MongotReadiness> GetReadinessAsync(CancellationToken ct) => Task.FromResult(Readiness);
        public Task<IReadOnlyList<MetricSample>> GetMetricsAsync(CancellationToken ct) => Task.FromResult(PrometheusTextParser.Parse("""
            mongot_jvm_memory_used_bytes{area="heap",id="G1 Old Gen"} 104857600
            mongot_jvm_memory_max_bytes{area="heap",id="G1 Old Gen"} 536870912
            mongot_process_cpu_usage 0.25
            """));
    }

    private sealed class Disk : IDiskSpaceProbe
    {
        public DiskUsage? Usage = new(1000, 600);
        public Task<DiskUsage?> ReadAsync(CancellationToken ct) => Task.FromResult(Usage);
    }

    private readonly FakeTimeProvider _clock = new(new DateTimeOffset(2026, 12, 21, 7, 0, 0, TimeSpan.Zero));
    private readonly FakeMongoAdmin _admin = new();
    private readonly Mongot _mongot = new();
    private readonly Disk _disk = new();
    private readonly SlowQueryLog _log = new();
    private readonly SetupState _setup = new();
    private readonly MetricsCollector _collector;
    private readonly DatabaseHealthMonitor _health;
    private readonly ResourceUsageMonitor _resources;

    public OverviewPageTests()
    {
        var history = new InMemoryMetricHistory(TimeSpan.FromHours(6), _clock);
        _admin.ServerStatus = BsonDocument.Parse("""
            { uptime: 7500, connections: { current: 51 }, globalLock: { currentQueue: { total: 0 } },
              wiredTiger: { cache: { "bytes currently in the cache": 1048576, "maximum bytes configured": 536870912 } } }
            """);
        _collector = new MetricsCollector(_mongot, _disk, history, _clock);
        _health = new DatabaseHealthMonitor(_admin, history, _clock);
        _resources = new ResourceUsageMonitor(_admin, _mongot, history, _clock);
        Services.AddSingleton<TimeProvider>(_clock);
        Services.AddSingleton<IMetricHistory>(history);
        Services.AddSingleton(_collector);
        Services.AddSingleton(_health);
        Services.AddSingleton(_resources);
        Services.AddSingleton(_setup);
        Services.AddSingleton(new SlowQueryMonitor(_admin, _log, _clock));
    }

    private async Task Poll()
    {
        await _collector.CollectOnceAsync(default);
        await _health.CollectOnceAsync(default);
        await _resources.CollectOnceAsync(default);
        _clock.Advance(TimeSpan.FromSeconds(10));
    }

    private static string Card(IRenderedComponent<Overview> page, string name) => page.Find($"[data-card='{name}']").TextContent;

    [Fact]
    public void Says_it_is_checking_before_the_first_reading()
    {
        var page = Render<Overview>();
        Assert.All(["Database", "Search", "Disk", "Why is it slow?"], name => Assert.Contains("Checking", Card(page, name)));
        Assert.Contains("Checking", page.Find("#why-slow").TextContent);
    }

    [Fact]
    public async Task Cards_show_a_healthy_stack_and_link_to_their_pages()
    {
        await Poll();
        var page = Render<Overview>();

        Assert.Contains("Running", Card(page, "Database"));
        Assert.Contains("51 connections, up 2 h 5 min", Card(page, "Database"));
        Assert.Contains("Ready", Card(page, "Search"));
        Assert.Contains("40% used", Card(page, "Disk"));
        Assert.Contains("Nothing", Card(page, "Why is it slow?"));
        Assert.Contains("Nothing stands out", page.Find("#why-slow").TextContent);
        Assert.All(page.FindAll("[data-card]"), c => Assert.Equal("Good", c.GetAttribute("data-state")));
        Assert.Equal("/search-indexes", page.Find("[data-card='Search']").GetAttribute("href"));
    }

    [Fact]
    public async Task Cards_say_what_is_wrong()
    {
        _admin.Failure = new MongoAdminException(MongoAdminFailure.Unreachable, "no route to mongod");
        _mongot.Readiness = MongotReadiness.Unreachable;
        _disk.Usage = new DiskUsage(100, 12);
        _setup.Report([new(SetupSteps.Connect, StepState.Failed, "refused")]);
        await Poll();
        var page = Render<Overview>();

        Assert.Contains("Not answering", Card(page, "Database"));
        Assert.Contains("no route to mongod", Card(page, "Database"));
        Assert.Contains("Not answering", Card(page, "Search"));
        Assert.Contains("stops building search indexes", Card(page, "Disk"));
        Assert.Contains("3 problems", Card(page, "Why is it slow?"));
        Assert.Equal("/#why-slow", page.Find("[data-card='Why is it slow?']").GetAttribute("href"));
        Assert.Equal("Bad", page.Find("[data-card='Why is it slow?']").GetAttribute("data-state"));
        Assert.Equal("Bad", page.Find("[data-card='Disk']").GetAttribute("data-state"));
    }

    [Fact]
    public async Task Why_is_it_slow_lists_each_problem_with_a_link_to_its_page()
    {
        _disk.Usage = new DiskUsage(100, 12);
        _setup.Report([new(SetupSteps.CacheSize, StepState.Failed, "refused")]);
        await Poll();
        var page = Render<Overview>();

        var problems = page.FindAll("#why-slow li");
        Assert.Equal(["Critical", "Warning"], problems.Select(p => p.GetAttribute("data-severity")));
        Assert.Contains("The disk is too full for search", problems[0].TextContent);
        Assert.Contains("1 setup check fails", problems[1].TextContent);
        Assert.Equal(["/#resources", "/setup"], problems.Select(p => p.QuerySelector("a")!.GetAttribute("href")));
    }

    [Fact]
    public async Task Charts_have_a_scale_times_and_values_to_hover()
    {
        await Poll();
        await Poll();
        var page = Render<Overview>();

        var heap = page.Find($"figure[data-series='{MetricNames.MongotHeapUsedBytes}']");
        Assert.Equal("100.0 MB of 512.0 MB", heap.QuerySelector("[data-chart-latest]")!.TextContent.Trim());
        Assert.Equal(["512.0 MB", "256.0 MB", "0 B"], heap.QuerySelectorAll(".chart-scale span").Select(s => s.TextContent));
        Assert.Equal(2, heap.QuerySelectorAll("time").Length);
        Assert.Equal(2, heap.QuerySelector("path[data-points]")!.GetAttribute("data-points")!.Split(' ').Length);
        Assert.Contains("now 100.0 MB, lowest 100.0 MB", heap.QuerySelector("svg")!.GetAttribute("aria-label"));

        var cpu = page.Find($"figure[data-series='{MetricNames.MongotCpuPercent}']");
        Assert.Equal("25%", cpu.QuerySelector("[data-chart-latest]")!.TextContent.Trim());
    }

    [Fact]
    public async Task Charts_do_not_show_an_old_value_as_the_current_one()
    {
        await Poll();
        await Poll();
        string Chart(IRenderedComponent<Overview> page) => page.Find($"figure[data-series='{MetricNames.MongodConnections}']").TextContent;

        _clock.Advance(TimeSpan.FromMinutes(10));
        Assert.Contains("No reading", Chart(Render<Overview>()));

        _clock.Advance(TimeSpan.FromHours(1));
        Assert.Contains("No readings in this time", Chart(Render<Overview>()));
    }

    [Fact]
    public async Task The_time_range_applies_to_every_chart()
    {
        await Poll();
        _clock.Advance(TimeSpan.FromMinutes(30));
        await Poll();
        await Poll();
        var page = Render<Overview>();
        int Points(string series) =>
            page.Find($"figure[data-series='{series}'] path[data-points]").GetAttribute("data-points")!.Split(' ').Length;
        Assert.Equal(3, Points(MetricNames.MongodConnections));
        Assert.Equal(3, Points(MetricNames.DiskUsedPercent));

        page.FindAll(".chart-range button").First(b => b.TextContent == "15 minutes").Click();

        Assert.Equal(2, Points(MetricNames.MongodConnections));
        Assert.Equal(2, Points(MetricNames.DiskUsedPercent));
        Assert.Equal("true", page.FindAll(".chart-range button")[0].GetAttribute("aria-pressed"));
    }
}

public class OverviewHostedPageTests(WebApplicationFactory<Program> factory) : IClassFixture<WebApplicationFactory<Program>>
{
    [Fact]
    public async Task Overview_is_served_interactive_with_the_chart_script_and_disk_caveat()
    {
        var html = await factory.CreateClient().GetStringAsync("/");
        Assert.Contains("<!--Blazor:", html);
        Assert.Matches("""src="chart(\.[a-z0-9]+)?\.js""", html);
        Assert.Contains("virtual disk", html);
        Assert.Contains("id=\"resources\"", html);
    }
}
