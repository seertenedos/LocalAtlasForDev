using DbOversight.Core.Health;
using DbOversight.Core.Metrics;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace DbOversight.Infrastructure.Metrics;

/// <summary>
/// Reads the database's health and the search engine and disk figures on a timer for the life of the app. The two run
/// side by side, so a database that does not answer never delays the other. One failed pass never stops polling.
/// </summary>
public sealed class MetricsPollingService : BackgroundService
{
    private readonly MetricsCollector _collector;
    private readonly DatabaseHealthMonitor _health;
    private readonly MetricsOptions _options;
    private readonly TimeProvider _clock;
    private readonly ILogger<MetricsPollingService> _log;

    public MetricsPollingService(MetricsCollector collector, DatabaseHealthMonitor health, MetricsOptions options, TimeProvider clock,
        ILogger<MetricsPollingService> log)
    {
        _collector = collector;
        _health = health;
        _options = options;
        _clock = clock;
        _log = log;
    }

    protected override Task ExecuteAsync(CancellationToken stoppingToken) =>
        Task.WhenAll(PollAsync(_collector.CollectOnceAsync, stoppingToken), PollAsync(_health.CollectOnceAsync, stoppingToken));

    private async Task PollAsync(Func<CancellationToken, Task> collect, CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(_options.PollInterval > TimeSpan.Zero ? _options.PollInterval : new MetricsOptions().PollInterval, _clock);
        do
        {
            try
            {
                await collect(stoppingToken);
            }
            catch (Exception e) when (!stoppingToken.IsCancellationRequested)
            {
                _log.LogWarning(e, "Metrics collection failed; will retry");
            }
        }
        while (await WaitAsync(timer, stoppingToken));
    }

    private static async Task<bool> WaitAsync(PeriodicTimer timer, CancellationToken ct)
    {
        try { return await timer.WaitForNextTickAsync(ct); }
        catch (OperationCanceledException) { return false; }
    }
}
