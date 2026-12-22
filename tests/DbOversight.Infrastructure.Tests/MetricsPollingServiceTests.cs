using DbOversight.Core.Health;
using DbOversight.Core.Metrics;
using DbOversight.Core.Models;
using DbOversight.Core.Ports;
using DbOversight.Core.Tests;
using DbOversight.Infrastructure.Metrics;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;

namespace DbOversight.Infrastructure.Tests;

public class MetricsPollingServiceTests
{
    private sealed class CountingMongot : IMongotClient
    {
        public int Calls;
        public bool FailFirst;
        public Task<MongotReadiness> GetReadinessAsync(CancellationToken ct)
        {
            if (Interlocked.Increment(ref Calls) == 1 && FailFirst) throw new InvalidOperationException("boom");
            return Task.FromResult(MongotReadiness.Ready);
        }
        public Task<IReadOnlyList<MetricSample>> GetMetricsAsync(CancellationToken ct)
            => Task.FromResult<IReadOnlyList<MetricSample>>([]);
    }

    private sealed class NoDisk : IDiskSpaceProbe
    {
        public Task<DiskUsage?> ReadAsync(CancellationToken ct) => Task.FromResult<DiskUsage?>(null);
    }

    private static async Task WaitFor(Func<bool> cond)
    {
        for (var i = 0; i < 200 && !cond(); i++) await Task.Delay(10);
        Assert.True(cond());
    }

    [Fact]
    public async Task Polls_immediately_then_on_each_interval_and_survives_a_failed_pass()
    {
        var clock = new FakeTimeProvider();
        var mongot = new CountingMongot { FailFirst = true };
        var history = new InMemoryMetricHistory(TimeSpan.FromHours(1), clock);
        var collector = new MetricsCollector(mongot, new NoDisk(), history, clock);
        var health = new DatabaseHealthMonitor(new FakeMongoAdmin(), history, clock);
        var svc = new MetricsPollingService(collector, health, new MetricsOptions { PollInterval = TimeSpan.FromSeconds(10) },
            clock, NullLogger<MetricsPollingService>.Instance);

        await svc.StartAsync(default);
        await WaitFor(() => mongot.Calls == 1);
        clock.Advance(TimeSpan.FromSeconds(10));
        await WaitFor(() => mongot.Calls == 2);
        clock.Advance(TimeSpan.FromSeconds(10));
        await WaitFor(() => mongot.Calls == 3);
        await svc.StopAsync(default);

        Assert.NotNull(collector.Latest);
        Assert.NotNull(health.Latest);
    }
}
