namespace LocalAtlas.Core.Ports;

/// <summary>Reads the database profiler (system.profile) of every user database.</summary>
public interface IQueryProfileSource
{
    /// <summary>
    /// Profiler documents newer than <paramref name="after"/> (all of them when null), each as relaxed extended JSON.
    /// </summary>
    Task<IReadOnlyList<string>> ReadEntriesAsync(DateTimeOffset? after, CancellationToken ct);
}
