using DbOversight.Core.Models;

namespace DbOversight.Core.Setup;

/// <summary>The outcome of one setup run. Versions is null when mongod could not be reached.</summary>
public sealed record SetupReport(
    IReadOnlyList<SetupStepResult> Steps,
    ServerVersions? Versions,
    string? CompatibilityWarning,
    DateTimeOffset FinishedAt)
{
    public bool AllDone => Steps.All(s => s.State == StepState.Done);
}
