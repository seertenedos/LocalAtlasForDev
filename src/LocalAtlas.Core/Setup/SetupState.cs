using LocalAtlas.Core.Models;

namespace LocalAtlas.Core.Setup;

/// <summary>
/// The live setup status shared by the background runner and the Setup page.
/// Changed fires on the runner's thread; pages marshal it with InvokeAsync.
/// </summary>
public sealed class SetupState
{
    private readonly Lock _gate = new();
    private readonly SemaphoreSlim _runRequested = new(0, 1);
    private IReadOnlyList<SetupStepResult> _steps = SetupSteps.All.Select(n => new SetupStepResult(n, StepState.Pending)).ToArray();
    private SetupReport? _last;

    public event Action? Changed;

    public IReadOnlyList<SetupStepResult> Steps { get { lock (_gate) return _steps; } }
    public SetupReport? LastReport { get { lock (_gate) return _last; } }
    public bool IsRunning => Steps.Any(s => s.State == StepState.Running);

    public void Report(IReadOnlyList<SetupStepResult> steps)
    {
        lock (_gate) _steps = steps;
        Changed?.Invoke();
    }

    public void Complete(SetupReport report)
    {
        lock (_gate)
        {
            _last = report;
            _steps = report.Steps;
        }
        Changed?.Invoke();
    }

    /// <summary>Replaces one step after a run, such as a later profiling sweep.</summary>
    public void UpdateStep(SetupStepResult step)
    {
        lock (_gate)
        {
            _steps = _steps.Select(s => s.Name == step.Name ? step : s).ToArray();
            if (_last is not null)
            {
                _last = _last with { Steps = _steps };
            }
        }
        Changed?.Invoke();
    }

    /// <summary>Asks the runner to check everything again now (the page's "Run checks again").</summary>
    public void RequestRun()
    {
        lock (_gate)
        {
            if (_runRequested.CurrentCount == 0)
            {
                _runRequested.Release();
            }
        }
    }

    /// <summary>True when a run was requested, false when the timeout passed first.</summary>
    public Task<bool> WaitForRunRequestAsync(TimeSpan timeout, CancellationToken ct) => _runRequested.WaitAsync(timeout, ct);
}
