namespace LocalAtlas.Core.Models;

public enum StepState { Pending, Running, Done, Failed }

/// <summary>One first-run setup step with its outcome. Error holds the raw failure text.</summary>
public sealed record SetupStepResult(string Name, StepState State, string? Error = null);

public sealed record ServerVersions(string Mongod, string? Mongot);

/// <summary>NotServing means mongot answered but is not ready (for example disk full, initial sync paused).</summary>
public enum MongotReadiness { Ready, NotServing, Unreachable }
