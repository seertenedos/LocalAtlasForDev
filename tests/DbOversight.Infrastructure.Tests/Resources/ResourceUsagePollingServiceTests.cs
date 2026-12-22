using DbOversight.Core.Metrics;
using DbOversight.Core.Models;
using DbOversight.Core.Ports;
using DbOversight.Core.Resources;
using DbOversight.Core.Tests;
using DbOversight.Infrastructure.Resources;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;

namespace DbOversight.Infrastructure.Tests.Resources;

public class ResourceUsagePollingServiceTests
{
    private sealed class CountingMongot : IMongotClient
    {
        public int Calls;
        public Task<MongotReadiness> GetReadinessAsync(CancellationToken ct) => Task.FromResult(MongotReadiness.Ready);
        public Task<IReadOnlyList<MetricSample>> GetMetricsAsync(CancellationToken ct)
        {
            Interlocked.Increment(ref Calls);
            return Task.FromResult<IReadOnlyList<MetricSample>>([]);
        }
    }

    /// <summary>Fails the first write, so the first pass throws out of the monitor.</summary>
    private sealed class ThrowOnceHistory(IMetricHistory inner) : IMetricHistory
    {
        private int _calls;
        public IReadOnlyCollection<string> SeriesNames => inner.SeriesNames;
        public void Record(string series, double value) => inner.Record(series, value);
        public void RecordBatch(IEnumerable<KeyValuePair<string, double>> values)
        {
            if (Interlocked.Increment(ref _calls) == 1) throw new InvalidOperationException("boom");
            inner.RecordBatch(values);
        }
        public IReadOnlyList<MetricPoint> Query(string series, DateTimeOffset since) => inner.Query(series, since);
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
        var mongot = new CountingMongot();
        var history = new ThrowOnceHistory(new InMemoryMetricHistory(TimeSpan.FromHours(1), clock));
        var options = new ResourceUsageOptions { PollInterval = TimeSpan.FromSeconds(30) };
        var monitor = new ResourceUsageMonitor(new FakeMongoAdmin(), mongot, history, clock);
        var svc = new ResourceUsagePollingService(monitor, options, clock, NullLogger<ResourceUsagePollingService>.Instance);

        await svc.StartAsync(default);
        await WaitFor(() => mongot.Calls == 1);
        clock.Advance(TimeSpan.FromSeconds(30));
        await WaitFor(() => mongot.Calls == 2 && monitor.Latest is not null);
        await svc.StopAsync(default);
    }
}
