using LocalAtlas.Core.Models;

namespace LocalAtlas.Core.Ports;

/// <summary>Admin commands against mongod. Implemented over MongoDB.Driver.</summary>
public interface IMongoAdmin
{
    Task<string> GetMongodVersionAsync(CancellationToken ct);
    Task<bool> IsReplicaSetInitiatedAsync(CancellationToken ct);
    Task<IReadOnlyList<string>> ListDatabasesAsync(CancellationToken ct);
    Task SetProfilingLevelAsync(string database, int level, CancellationToken ct);
}
