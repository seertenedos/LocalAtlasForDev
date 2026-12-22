using DbOversight.Core.QueryCheck;

namespace DbOversight.Web.Queries;

/// <summary>Reads the profiler every second while a query check runs, before a busy test run can overwrite it.</summary>
public sealed class QueryCheckPoller(QueryCheckSession check, TimeProvider time) : BackgroundService
{
    public static readonly TimeSpan Interval = TimeSpan.FromSeconds(1);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(Interval, time);
        try
        {
            while (await timer.WaitForNextTickAsync(stoppingToken)) await check.PollAsync(stoppingToken);
        }
        catch (OperationCanceledException)
        {
            // The app is stopping.
        }
    }
}
