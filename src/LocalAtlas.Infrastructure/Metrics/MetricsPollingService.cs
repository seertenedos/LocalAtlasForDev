using LocalAtlas.Core.Metrics;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace LocalAtlas.Infrastructure.Metrics;

/// <summary>Runs the collector on a timer for the life of the app. One failed pass never stops polling.</summary>
public sealed class MetricsPollingService : BackgroundService
{
    private readonly MetricsCollector _collector;
    private readonly MetricsOptions _options;
    private readonly TimeProvider _clock;
    private readonly ILogger<MetricsPollingService> _log;

    public MetricsPollingService(MetricsCollector collector, MetricsOptions options, TimeProvider clock,
        ILogger<MetricsPollingService> log)
    {
        _collector = collector;
        _options = options;
        _clock = clock;
        _log = log;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(_options.PollInterval > TimeSpan.Zero ? _options.PollInterval : new MetricsOptions().PollInterval, _clock);
        do
        {
            try
            {
                await _collector.CollectOnceAsync(stoppingToken);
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
