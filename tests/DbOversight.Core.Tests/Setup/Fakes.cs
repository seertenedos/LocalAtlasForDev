using DbOversight.Core.Models;
using DbOversight.Core.Ports;
using Microsoft.Extensions.Time.Testing;
using MongoDB.Bson;

namespace DbOversight.Core.Tests.Setup;

/// <summary>Hand-written fake: each behaviour is a settable field so a test states only what it changes.</summary>
internal sealed class FakeMongoAdmin : IMongoAdmin
{
    public Exception? PingError;
    public string Version = "9.0.9";
    public bool ReplicaSetInitiated = true;
    public List<string> Users = ["admin", "mongotUser"];
    public List<string> Databases = ["admin", "config", "local"];
    public Dictionary<string, ProfilingStatus> Profiling = new();
    public Dictionary<string, Exception> ProfilingErrors = new();
    public long? CacheBytes = 512L * 1024 * 1024;
    public double FsUsed = 10, FsTotal = 100;
    public Exception? CacheError;

    public List<(string Db, int Level)> ProfilingSet = [];
    public List<(string Db, long Bytes)> Resized = [];
    public List<long> CacheSet = [];

    public Task PingAsync(CancellationToken ct) => PingError is null ? Task.CompletedTask : Task.FromException(PingError);
    public Task<string> GetMongodVersionAsync(CancellationToken ct) => Task.FromResult(Version);
    public Task<bool> IsReplicaSetInitiatedAsync(CancellationToken ct) => Task.FromResult(ReplicaSetInitiated);
    public Task<IReadOnlyList<string>> ListUsersAsync(CancellationToken ct) => Task.FromResult<IReadOnlyList<string>>(Users);
    public Task<IReadOnlyList<string>> ListDatabasesAsync(CancellationToken ct) => Task.FromResult<IReadOnlyList<string>>(Databases);
    public Task<IReadOnlyList<string>> ListCollectionsAsync(string database, CancellationToken ct) => throw new NotSupportedException();

    public Task<ProfilingStatus> GetProfilingStatusAsync(string database, CancellationToken ct) =>
        ProfilingErrors.TryGetValue(database, out var e) ? Task.FromException<ProfilingStatus>(e)
        : Task.FromResult(Profiling.GetValueOrDefault(database, new ProfilingStatus(0, 100)));

    public Task SetProfilingAsync(string database, int level, int? slowMs, CancellationToken ct)
    {
        ProfilingSet.Add((database, level));
        Profiling[database] = new ProfilingStatus(level, slowMs ?? 100);
        return Task.CompletedTask;
    }

    public Dictionary<string, long> ProfileSizes = new();

    public Task<long?> GetProfileCollectionSizeAsync(string database, CancellationToken ct) =>
        Task.FromResult(ProfileSizes.TryGetValue(database, out var s) ? s : (long?)null);

    public Task ResizeProfileCollectionAsync(string database, long bytes, CancellationToken ct)
    {
        Resized.Add((database, bytes));
        ProfileSizes[database] = bytes;
        return Task.CompletedTask;
    }

    public Task<IReadOnlyList<BsonDocument>> ReadProfileAsync(string database, DateTimeOffset? from, int limit, CancellationToken ct) => throw new NotSupportedException();

    public Task<IReadOnlyList<DbOversight.Core.QueryCheck.ViewDefinition>> ListViewsAsync(string database, CancellationToken ct) => throw new NotSupportedException();
    public Task WriteProfileMarkerAsync(string database, string marker, CancellationToken ct) => throw new NotSupportedException();
    public Task<DateTimeOffset?> FindProfileMarkerAsync(string database, string marker, CancellationToken ct) => throw new NotSupportedException();
    public Task<BsonDocument> GetServerStatusAsync(CancellationToken ct)
    {
        var cache = new BsonDocument();
        if (CacheBytes is { } b) cache["maximum bytes configured"] = b;
        return Task.FromResult(new BsonDocument("wiredTiger", new BsonDocument("cache", cache)));
    }

    public Task<BsonDocument> GetDbStatsAsync(string database, CancellationToken ct) =>
        Task.FromResult(new BsonDocument { ["fsUsedSize"] = FsUsed, ["fsTotalSize"] = FsTotal });

    public Task<IReadOnlyList<BsonDocument>> ListIndexesAsync(string database, string collection, CancellationToken ct) => throw new NotSupportedException();
    public Task<IReadOnlyList<BsonDocument>> GetIndexStatsAsync(string database, string collection, CancellationToken ct) => throw new NotSupportedException();
    public Task<IReadOnlyList<BsonDocument>> GetQueryStatsAsync(CancellationToken ct) => throw new NotSupportedException();

    public Task SetCacheSizeAsync(long bytes, CancellationToken ct)
    {
        if (CacheError is not null) return Task.FromException(CacheError);
        CacheSet.Add(bytes);
        CacheBytes = bytes;
        return Task.CompletedTask;
    }

    public Task DropDatabaseAsync(string database, CancellationToken ct) => Task.CompletedTask;
    public Task CreateIndexAsync(string database, string collection, string name, IReadOnlyList<DbOversight.Core.Indexes.IndexKey> keys, CancellationToken ct) => Task.CompletedTask;
    public Task SetIndexHiddenAsync(string database, string collection, string name, bool hidden, CancellationToken ct) => Task.CompletedTask;
}

internal sealed class FakeMongot : IMongotClient
{
    public MongotReadiness Readiness = MongotReadiness.Ready;
    public Task<MongotReadiness> GetReadinessAsync(CancellationToken ct) => Task.FromResult(Readiness);
    public Task<IReadOnlyList<DbOversight.Core.Metrics.MetricSample>> GetMetricsAsync(CancellationToken ct) => throw new NotSupportedException();
}

/// <summary>Advances the fake clock by one second on every poll, so timeouts elapse without real waiting.</summary>
internal sealed class FakeProbe(FakeTimeProvider clock) : ISearchProbe
{
    public int QueryableAfterPolls = 1;
    public int QueryErrors;
    public int HitsAfterQueries = 1;
    public Exception? PrepareError;
    public int PrepareErrors;
    public int Polls, Queries;
    public bool Prepared, CleanedUp;

    public Task PrepareAsync(CancellationToken ct)
    {
        clock.Advance(TimeSpan.FromSeconds(1));
        if (PrepareError is not null) return Task.FromException(PrepareError);
        if (PrepareErrors-- > 0) return Task.FromException(new MongoAdminException(MongoAdminFailure.CommandFailed, "gRPC stream establishment was cancelled"));
        Prepared = true;
        return Task.CompletedTask;
    }

    public Task<bool> IsQueryableAsync(CancellationToken ct)
    {
        clock.Advance(TimeSpan.FromSeconds(1));
        return Task.FromResult(++Polls >= QueryableAfterPolls);
    }

    public Task<int> QueryAsync(CancellationToken ct)
    {
        clock.Advance(TimeSpan.FromSeconds(1));
        if (QueryErrors-- > 0)
        {
            return Task.FromException<int>(new MongoAdminException(MongoAdminFailure.CommandFailed, "gRPC stream establishment was cancelled"));
        }
        return Task.FromResult(++Queries >= HitsAfterQueries ? 1 : 0);
    }

    public Task CleanupAsync(CancellationToken ct)
    {
        CleanedUp = true;
        return Task.CompletedTask;
    }
}
