namespace DbOversight.Core.Ports;

/// <summary>
/// A throwaway search index on a scratch collection, used by setup to prove mongod and mongot are wired
/// end to end. Lives in its own database so cleanup is one drop.
/// </summary>
public interface ISearchProbe
{
    /// <summary>Inserts a probe document and creates the probe search index. Safe to call again.</summary>
    Task PrepareAsync(CancellationToken ct);

    Task<bool> IsQueryableAsync(CancellationToken ct);

    /// <summary>Runs $search for the probe word and returns the number of hits.</summary>
    Task<int> QueryAsync(CancellationToken ct);

    /// <summary>Drops the probe database, and with it the index.</summary>
    Task CleanupAsync(CancellationToken ct);
}
