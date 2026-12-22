using DbOversight.Core.Queries;
using DbOversight.Core.Tests;
using DbOversight.Web.Queries;
using Microsoft.Extensions.Time.Testing;

namespace DbOversight.Web.Tests;

public class SlowQueryPollerTests
{
    [Fact]
    public async Task Poller_reads_the_profiler_at_start_and_again_every_interval()
    {
        var admin = new FakeMongoAdmin();
        admin.AddProfile("shop", """{"op":"query","ns":"shop.orders","command":{"find":"orders","filter":{"a":1}},"docsExamined":9,"nreturned":1,"ts":{"$date":"2026-12-21T05:00:00Z"}}""");
        var time = new FakeTimeProvider();
        var monitor = new SlowQueryMonitor(admin, new SlowQueryLog(), time);
        using var poller = new SlowQueryPoller(monitor, time);

        await poller.StartAsync(CancellationToken.None);
        await WaitFor(() => admin.ProfileReads.Count == 1);
        time.Advance(SlowQueryPoller.Interval);
        await WaitFor(() => admin.ProfileReads.Count == 2);
        await poller.StopAsync(CancellationToken.None);

        Assert.Single(monitor.Snapshot().Queries);
    }

    private static async Task WaitFor(Func<bool> condition)
    {
        for (var i = 0; i < 200 && !condition(); i++) await Task.Delay(10);
        Assert.True(condition());
    }
}
