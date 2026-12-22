using Bunit;
using DbOversight.Core.Indexes;
using DbOversight.Core.Ports;
using DbOversight.Core.Queries;
using DbOversight.Core.Tests;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using IndexAdvicePage = DbOversight.Web.Components.Pages.IndexAdvice;

namespace DbOversight.Web.Tests;

/// <summary>The buttons on Index advice, over a fake database.</summary>
public class IndexAdvicePageTests : BunitContext
{
    private const string Scan = """{"op":"query","ns":"shop.orders","command":{"find":"orders","filter":{"customerId":7}},"docsExamined":2000,"nreturned":40,"planSummary":"COLLSCAN","ts":{"$date":"2026-12-21T05:00:00.000Z"}}""";
    private const string StatusIndex = """{"name":"status_1","key":{"status":1},"accesses":{"ops":{"$numberLong":"0"},"since":{"$date":"2026-12-21T01:00:00Z"}},"spec":{"key":{"status":1},"name":"status_1"}}""";

    private readonly FakeMongoAdmin _admin = new();

    private async Task<IRenderedComponent<IndexAdvicePage>> RenderPageAsync()
    {
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 12, 21, 6, 0, 0, TimeSpan.Zero));
        _admin.AddProfile("shop", Scan);
        _admin.AddIndexStats("shop", "orders", StatusIndex);
        var monitor = new SlowQueryMonitor(_admin, new SlowQueryLog(), clock);
        await monitor.PollAsync(default);
        Services.AddSingleton<TimeProvider>(clock);
        Services.AddSingleton<IMongoAdmin>(_admin);
        Services.AddSingleton(monitor);
        Services.AddSingleton(new IndexChanger(_admin));
        return Render<IndexAdvicePage>();
    }

    [Fact]
    public async Task Creating_a_suggested_index_removes_the_suggestion()
    {
        var page = await RenderPageAsync();
        await page.Find("[data-action='create']").ClickAsync(new());

        Assert.Contains("Created customerId_1 on shop.orders", page.Find("#ix-message.si-alert-ok").TextContent);
        Assert.Empty(page.FindAll("[data-action='create']"));
        Assert.Contains("An index already fits", page.Markup);
        // The pressed button is gone, so the result takes the focus.
        JSInterop.VerifyFocusAsyncInvoke();
    }

    [Fact]
    public async Task While_an_index_is_built_the_page_says_so_and_allows_no_other_change()
    {
        _admin.Building = new TaskCompletionSource();
        var page = await RenderPageAsync();
        var click = page.Find("[data-action='create']").ClickAsync(new());

        Assert.Contains("Creating customerId_1 on shop.orders", page.Find("#ix-working").TextContent);
        Assert.All(page.FindAll("button"), b => Assert.True(b.HasAttribute("disabled")));

        _admin.Building.SetResult();
        await click;
        Assert.Empty(page.FindAll("#ix-working"));
        Assert.All(page.FindAll("button"), b => Assert.False(b.HasAttribute("disabled")));
    }

    [Fact]
    public async Task An_unused_index_can_be_hidden_and_brought_back()
    {
        var page = await RenderPageAsync();
        await page.Find("tr[data-index='shop.orders/status_1'] [data-action='hide']").ClickAsync(new());

        Assert.Contains("Hid status_1", page.Find("#ix-message").TextContent);
        Assert.Contains("dropIndex(\"status_1\")", page.Find("#ix-hidden").TextContent);
        Assert.Empty(page.FindAll("[data-action='hide']"));

        await page.Find("#ix-hidden [data-action='unhide']").ClickAsync(new());

        Assert.Contains("back in use", page.Find("#ix-message").TextContent);
        Assert.Empty(page.FindAll("#ix-hidden"));
        Assert.Single(page.FindAll("[data-action='hide']"));
    }

    [Fact]
    public async Task A_slow_refresh_does_not_put_an_older_list_back()
    {
        var page = await RenderPageAsync();
        var slow = _admin.SlowIndexStats = new TaskCompletionSource();
        var refresh = page.FindAll("button").First(b => b.TextContent == "Refresh").ClickAsync(new());
        await page.Find("[data-action='hide']").ClickAsync(new());

        slow.SetResult();
        await refresh;

        Assert.Single(page.FindAll("#ix-hidden [data-action='unhide']"));
        Assert.Empty(page.FindAll("[data-action='hide']"));
    }

    [Fact]
    public async Task A_failed_change_is_shown_as_a_failure_and_the_page_stays()
    {
        _admin.ChangeFailure = new MongoAdminException(MongoAdminFailure.CommandFailed, "not enough disk");
        var page = await RenderPageAsync();
        await page.Find("[data-action='create']").ClickAsync(new());

        var message = page.Find("#ix-message.si-alert-bad");
        Assert.Contains("Could not create customerId_1: not enough disk", message.TextContent);
        Assert.Single(page.FindAll("[data-action='create']"));
    }
}
