using DbOversight.Core.Queries;

namespace DbOversight.Web.Queries;

/// <summary>Reads the database profiler into the slow query log every few seconds for as long as the app runs.</summary>
public sealed class SlowQueryPoller(SlowQueryMonitor monitor, TimeProvider time) : BackgroundService
{
    public static readonly TimeSpan Interval = TimeSpan.FromSeconds(5);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(Interval, time);
        try
        {
            do
            {
                // A failed read is recorded on the monitor's status and tried again on the next tick.
                await monitor.PollAsync(stoppingToken);
            }
            while (await timer.WaitForNextTickAsync(stoppingToken));
        }
        catch (OperationCanceledException)
        {
            // The app is stopping.
        }
    }
}
