using DbOversight.Core.Resources;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace DbOversight.Infrastructure.Resources;

/// <summary>Reads memory and disk use on a timer for the life of the app. One failed pass never stops polling.</summary>
public sealed class ResourceUsagePollingService(
    ResourceUsageMonitor monitor, ResourceUsageOptions options, TimeProvider clock, ILogger<ResourceUsagePollingService> log)
    : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var interval = options.PollInterval > TimeSpan.Zero ? options.PollInterval : new ResourceUsageOptions().PollInterval;
        using var timer = new PeriodicTimer(interval, clock);
        do
        {
            try
            {
                await monitor.CollectOnceAsync(stoppingToken);
            }
            catch (Exception e) when (!stoppingToken.IsCancellationRequested)
            {
                log.LogWarning(e, "Resource usage collection failed; will retry");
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
