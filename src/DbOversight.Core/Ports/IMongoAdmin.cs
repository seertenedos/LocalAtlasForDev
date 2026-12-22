using DbOversight.Core.Indexes;
using DbOversight.Core.Models;
using DbOversight.Core.QueryCheck;
using MongoDB.Bson;

namespace DbOversight.Core.Ports;

/// <summary>
/// Admin commands against mongod. Implemented over MongoDB.Driver.
/// Every method throws <see cref="MongoAdminException"/> when mongod refuses or cannot be reached, so Core
/// can tell unreachable, unauthorized and unsupported apart without referencing the driver.
/// Results that vary by server version are returned as raw BSON so Core can parse them tolerantly.
/// </summary>
public interface IMongoAdmin
{
    /// <summary>Runs ping, which also proves the credentials.</summary>
    Task PingAsync(CancellationToken ct);

    Task<string> GetMongodVersionAsync(CancellationToken ct);
    Task<bool> IsReplicaSetInitiatedAsync(CancellationToken ct);

    /// <summary>User names defined in the admin database.</summary>
    Task<IReadOnlyList<string>> ListUsersAsync(CancellationToken ct);

    Task<IReadOnlyList<string>> ListDatabasesAsync(CancellationToken ct);

    /// <summary>Regular collections only: no views, no time-series buckets, no system.* collections.</summary>
    Task<IReadOnlyList<string>> ListCollectionsAsync(string database, CancellationToken ct);

    /// <summary>The views in a database.</summary>
    Task<IReadOnlyList<ViewDefinition>> ListViewsAsync(string database, CancellationToken ct);

    Task<ProfilingStatus> GetProfilingStatusAsync(string database, CancellationToken ct);

    /// <summary>Level is per database. slowMs, when given, is instance-wide.</summary>
    Task SetProfilingAsync(string database, int level, int? slowMs, CancellationToken ct);

    /// <summary>Max size of the capped system.profile collection, or null when it does not exist yet.</summary>
    Task<long?> GetProfileCollectionSizeAsync(string database, CancellationToken ct);

    /// <summary>
    /// Recreates system.profile as a capped collection of the given size (the default 1 MB wraps in seconds at
    /// level 2). Turns profiling off while it does so and restores the previous level.
    /// </summary>
    Task ResizeProfileCollectionAsync(string database, long bytes, CancellationToken ct);

    /// <summary>
    /// system.profile entries with ts at or after <paramref name="from"/> (all when null), oldest first, at most
    /// <paramref name="limit"/>. Inclusive because ts has millisecond resolution and entries share it: callers
    /// de-duplicate the boundary. Entries from this app (its appName) are filtered out on the server.
    /// </summary>
    Task<IReadOnlyList<BsonDocument>> ReadProfileAsync(string database, DateTimeOffset? from, int limit, CancellationToken ct);

    /// <summary>Runs a query that does nothing, so that the profiler records an entry holding this text.</summary>
    Task WriteProfileMarkerAsync(string database, string marker, CancellationToken ct);

    /// <summary>When the marker was recorded, by the server's clock, or null when system.profile no longer holds it.</summary>
    Task<DateTimeOffset?> FindProfileMarkerAsync(string database, string marker, CancellationToken ct);

    Task<BsonDocument> GetServerStatusAsync(CancellationToken ct);
    Task<BsonDocument> GetDbStatsAsync(string database, CancellationToken ct);
    Task<IReadOnlyList<BsonDocument>> ListIndexesAsync(string database, string collection, CancellationToken ct);
    Task<IReadOnlyList<BsonDocument>> GetIndexStatsAsync(string database, string collection, CancellationToken ct);

    /// <summary>
    /// Builds an index and returns when it is ready, which can take a while on a large collection. An index that already
    /// exists with the same fields and name is not an error. MongoDB creates the collection when it does not exist.
    /// </summary>
    Task CreateIndexAsync(string database, string collection, string name, IReadOnlyList<IndexKey> keys, CancellationToken ct);

    /// <summary>
    /// Hides an index from the query planner, or shows it again. A hidden index is still kept up to date and still
    /// enforces uniqueness and expiry. Either change resets its usage count.
    /// </summary>
    Task SetIndexHiddenAsync(string database, string collection, string name, bool hidden, CancellationToken ct);

    /// <summary>$queryStats output. Throws with <see cref="MongoAdminFailure.Unsupported"/> where the server lacks it.</summary>
    Task<IReadOnlyList<BsonDocument>> GetQueryStatsAsync(CancellationToken ct);

    /// <summary>Sets the WiredTiger cache size at runtime (wiredTigerEngineRuntimeConfig). Not persisted across restarts.</summary>
    Task SetCacheSizeAsync(long bytes, CancellationToken ct);

    /// <summary>Drops a whole database. Dropping one that does not exist is not an error.</summary>
    Task DropDatabaseAsync(string database, CancellationToken ct);
}

public enum MongoAdminFailure { Unreachable, Unauthorized, Unsupported, CommandFailed }

/// <summary>A failed admin call, classified. Message holds the server's own text; Code its error code if any.</summary>
public sealed class MongoAdminException(MongoAdminFailure failure, string message, int? code = null, Exception? inner = null)
    : Exception(message, inner)
{
    public MongoAdminFailure Failure { get; } = failure;
    public int? Code { get; } = code;
}
