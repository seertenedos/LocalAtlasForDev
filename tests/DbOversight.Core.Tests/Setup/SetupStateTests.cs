using DbOversight.Core.Models;
using DbOversight.Core.Setup;

namespace DbOversight.Core.Tests.Setup;

public class SetupStateTests
{
    private static readonly DateTimeOffset T0 = new(2026, 12, 21, 0, 0, 0, TimeSpan.Zero);

    private static SetupReport Report(params SetupStepResult[] steps) => new(steps, new ServerVersions("9.0.9", null), null, T0);

    [Fact]
    public void Starts_with_every_step_pending_and_no_report()
    {
        var state = new SetupState();
        Assert.Equal(SetupSteps.All, state.Steps.Select(s => s.Name));
        Assert.All(state.Steps, s => Assert.Equal(StepState.Pending, s.State));
        Assert.Null(state.LastReport);
        Assert.False(state.IsRunning);
    }

    [Fact]
    public void Progress_marks_running_and_completion_stores_the_report()
    {
        var state = new SetupState();
        var changes = 0;
        state.Changed += () => changes++;

        state.Report([new SetupStepResult(SetupSteps.Connect, StepState.Running)]);
        Assert.True(state.IsRunning);

        var report = Report(new SetupStepResult(SetupSteps.Connect, StepState.Done));
        state.Complete(report);
        Assert.False(state.IsRunning);
        Assert.Same(report, state.LastReport);
        Assert.Equal(report.Steps, state.Steps);
        Assert.Equal(2, changes);
    }

    [Fact]
    public void A_sweep_replaces_only_the_steps_it_checked_and_moves_the_time()
    {
        var state = new SetupState();
        state.Complete(Report(
            new SetupStepResult(SetupSteps.Connect, StepState.Done),
            new SetupStepResult(SetupSteps.Profiling, StepState.Done, Detail: "Level 2 on 1 databases")));

        state.UpdateSteps([new SetupStepResult(SetupSteps.Profiling, StepState.Failed, Error: "x")], T0.AddMinutes(1));

        Assert.Equal(StepState.Failed, state.Steps.Single(s => s.Name == SetupSteps.Profiling).State);
        Assert.Equal(StepState.Done, state.Steps.Single(s => s.Name == SetupSteps.Connect).State);
        Assert.False(state.LastReport!.AllDone);
        Assert.Equal(T0.AddMinutes(1), state.LastReport.FinishedAt);
    }

    [Fact]
    public async Task Run_requests_wake_the_waiter_once()
    {
        var state = new SetupState();
        state.RequestRun();
        state.RequestRun();
        Assert.True(await state.WaitForRunRequestAsync(TimeSpan.FromSeconds(5), CancellationToken.None));
        Assert.False(await state.WaitForRunRequestAsync(TimeSpan.FromMilliseconds(10), CancellationToken.None));
    }
}
