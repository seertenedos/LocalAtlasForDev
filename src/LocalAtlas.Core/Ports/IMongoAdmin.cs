using LocalAtlas.Core.Models;
using MongoDB.Bson;

namespace LocalAtlas.Core.Ports;

/// <summary>
/// Admin commands against mongod. Implemented over MongoDB.Driver.
/// Methods throw when mongod refuses or cannot be reached; callers that report status catch and show the message.
/// Results that vary by server version are returned as raw BSON so Core can parse them tolerantly.
/// </summary>
public interface IMongoAdmin
{
    /// <summary>Runs ping. Throws if mongod is unreachable or rejects the credentials.</summary>
    Task PingAsync(CancellationToken ct);

    Task<string> GetMongodVersionAsync(CancellationToken ct);
    Task<bool> IsReplicaSetInitiatedAsync(CancellationToken ct);

    /// <summary>User names defined in the admin database.</summary>
    Task<IReadOnlyList<string>> ListUsersAsync(CancellationToken ct);

    Task<IReadOnlyList<string>> ListDatabasesAsync(CancellationToken ct);
    Task<IReadOnlyList<string>> ListCollectionsAsync(string database, CancellationToken ct);

    Task<ProfilingStatus> GetProfilingStatusAsync(string database, CancellationToken ct);
    Task SetProfilingLevelAsync(string database, int level, CancellationToken ct);

    /// <summary>system.profile entries with ts after <paramref name="after"/> (all when null), oldest first.</summary>
    Task<IReadOnlyList<BsonDocument>> ReadProfileAsync(string database, DateTime? after, int limit, CancellationToken ct);

    Task<BsonDocument> GetServerStatusAsync(CancellationToken ct);
    Task<BsonDocument> GetDbStatsAsync(string database, CancellationToken ct);
    Task<IReadOnlyList<BsonDocument>> ListIndexesAsync(string database, string collection, CancellationToken ct);
    Task<IReadOnlyList<BsonDocument>> GetIndexStatsAsync(string database, string collection, CancellationToken ct);

    /// <summary>$queryStats output. Throws where the server does not support it.</summary>
    Task<IReadOnlyList<BsonDocument>> GetQueryStatsAsync(CancellationToken ct);

    /// <summary>Sets the WiredTiger cache size at runtime (wiredTigerEngineRuntimeConfig). Not persisted across restarts.</summary>
    Task SetCacheSizeAsync(long bytes, CancellationToken ct);
}
