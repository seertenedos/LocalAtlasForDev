namespace DbOversight.Core.Models;

public enum StepState { Pending, Running, Done, Failed }

/// <summary>One setup step with its outcome. Error holds the raw failure text; Detail a short result such as a version.</summary>
public sealed record SetupStepResult(string Name, StepState State, string? Error = null, string? Detail = null);

public sealed record ServerVersions(string Mongod, string? Mongot);

/// <summary>NotServing means mongot answered but is not ready (for example disk full, initial sync paused).</summary>
public enum MongotReadiness { Ready, NotServing, Unreachable }

/// <summary>Profiler settings of one database. Level 0 off, 1 slow only, 2 everything.</summary>
public sealed record ProfilingStatus(int Level, int SlowMs);
