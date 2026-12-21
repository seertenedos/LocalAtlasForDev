using LocalAtlas.Core.Models;
using LocalAtlas.Core.Setup;

namespace LocalAtlas.Web.Setup;

/// <summary>
/// Runs setup at startup and keeps it true: retries while any step fails, then sweeps profiling onto new
/// databases. A "Run checks again" request from the Setup page starts a full run at once.
/// </summary>
public sealed class SetupRunner(SetupSequence sequence, SetupState state, SetupOptions options, ILogger<SetupRunner> log)
    : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!options.RunInBackground)
        {
            return;
        }

        var fullRun = true;
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                if (fullRun)
                {
                    var report = await sequence.RunAsync(new Progress(state), stoppingToken);
                    state.Complete(report);
                    LogReport(report);
                }
                else
                {
                    foreach (var step in await sequence.SweepAsync(stoppingToken))
                    {
                        state.UpdateStep(step);
                    }
                }

                var passed = state.LastReport?.AllDone == true;
                var wait = passed ? options.ProfilingSweepInterval : options.RetryInterval;
                var requested = await state.WaitForRunRequestAsync(wait, stoppingToken);
                // Sweep profiling only once everything passed; otherwise rerun the lot.
                fullRun = requested || !passed;
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception e)
            {
                // Never let a bug here stop the host: the rest of the app is still useful.
                log.LogError(e, "Setup run crashed; retrying");
                fullRun = true;
                await Task.Delay(options.RetryInterval, stoppingToken).ContinueWith(_ => { }, TaskScheduler.Default);
            }
        }
    }

    private void LogReport(SetupReport report)
    {
        foreach (var failed in report.Steps.Where(s => s.State == StepState.Failed))
        {
            log.LogWarning("Setup step {Step} failed: {Error}", failed.Name, failed.Error);
        }
        if (report.AllDone)
        {
            log.LogInformation("Setup passed: mongod {Version}", report.Versions?.Mongod);
        }
    }

    // Synchronous on purpose: Progress<T> would post to the thread pool and could report out of order.
    private sealed class Progress(SetupState state) : IProgress<IReadOnlyList<SetupStepResult>>
    {
        public void Report(IReadOnlyList<SetupStepResult> value) => state.Report(value);
    }
}
