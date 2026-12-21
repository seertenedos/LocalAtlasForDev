using LocalAtlas.Core.Models;
using LocalAtlas.Core.Ports;
using LocalAtlas.Core.QueryCheck;
using MongoDB.Bson;

namespace LocalAtlas.Core.Tests;

/// <summary>In-memory IMongoAdmin for tests. Holds profiler entries and $indexStats output per database and collection.</summary>
public sealed class FakeMongoAdmin : IMongoAdmin
{
    public Dictionary<string, List<string>> Collections { get; } = [];
    public Dictionary<string, List<BsonDocument>> Profile { get; } = [];
    public Dictionary<string, List<BsonDocument>> IndexStats { get; } = [];
    public List<(string Database, DateTimeOffset? From, int Limit)> ProfileReads { get; } = [];
    public Exception? Failure { get; set; }
    public List<string> DroppedDatabases { get; } = [];

    public void AddProfile(string database, params string[] entriesJson)
    {
        if (!Collections.ContainsKey(database)) Collections[database] = [];
        if (!Profile.TryGetValue(database, out var list)) Profile[database] = list = [];
        list.AddRange(entriesJson.Select(BsonDocument.Parse));
    }

    public void AddIndexStats(string database, string collection, params string[] statsJson)
    {
        if (!Collections.TryGetValue(database, out var names)) Collections[database] = names = [];
        if (!names.Contains(collection)) names.Add(collection);
        IndexStats[$"{database}.{collection}"] = statsJson.Select(BsonDocument.Parse).ToList();
    }

    private void ThrowIfFailing()
    {
        if (Failure is not null) throw Failure;
    }

    public Task<IReadOnlyList<string>> ListDatabasesAsync(CancellationToken ct)
    {
        ThrowIfFailing();
        return Task.FromResult<IReadOnlyList<string>>(Collections.Keys.ToList());
    }

    public Task<IReadOnlyList<string>> ListCollectionsAsync(string database, CancellationToken ct)
    {
        ThrowIfFailing();
        return Task.FromResult<IReadOnlyList<string>>(Collections.GetValueOrDefault(database, []).ToList());
    }

    public Task<IReadOnlyList<BsonDocument>> ReadProfileAsync(string database, DateTimeOffset? from, int limit, CancellationToken ct)
    {
        ThrowIfFailing();
        ProfileReads.Add((database, from, limit));
        var entries = Profile.GetValueOrDefault(database, [])
            .Where(d => from is null || d["ts"].ToUniversalTime() >= from.Value.UtcDateTime)
            .OrderBy(d => d["ts"].ToUniversalTime())
            .Take(limit)
            .ToList();
        return Task.FromResult<IReadOnlyList<BsonDocument>>(entries);
    }

    public Task<IReadOnlyList<BsonDocument>> GetIndexStatsAsync(string database, string collection, CancellationToken ct)
    {
        ThrowIfFailing();
        return Task.FromResult<IReadOnlyList<BsonDocument>>(IndexStats.GetValueOrDefault($"{database}.{collection}", []));
    }

    public Task<ProfilingStatus> GetProfilingStatusAsync(string database, CancellationToken ct) =>
        Task.FromResult(new ProfilingStatus(ProfilingLevels.GetValueOrDefault(database, 2), 100));

    /// <summary>Level per database; 2 when not set.</summary>
    public Dictionary<string, int> ProfilingLevels { get; } = [];
    /// <summary>The server's clock, which stamps markers.</summary>
    public DateTimeOffset Now { get; set; } = new(2026, 12, 21, 5, 0, 0, TimeSpan.Zero);

    /// <summary>What dropDatabase does to the profiler: the entries go and the level returns to 0.</summary>
    public void LoseProfile(string database, int levelAfter = 0)
    {
        Profile.Remove(database);
        ProfilingLevels[database] = levelAfter;
    }

    public List<ViewDefinition> Views { get; } = [];
    public Task<IReadOnlyList<ViewDefinition>> ListViewsAsync(string database, CancellationToken ct) => Task.FromResult<IReadOnlyList<ViewDefinition>>(Views);

    public Task WriteProfileMarkerAsync(string database, string marker, CancellationToken ct)
    {
        ThrowIfFailing();
        if (ProfilingLevels.GetValueOrDefault(database, 2) == 2)
            AddProfile(database, $$"""{"op":"query","ns":"{{database}}.localatlas_marker","command":{"find":"localatlas_marker","comment":"{{marker}}"},"appName":"LocalAtlas","ts":{"$date":"{{Now:yyyy-MM-ddTHH:mm:ss.fffZ}}"} }""");
        return Task.CompletedTask;
    }

    public Task<DateTimeOffset?> FindProfileMarkerAsync(string database, string marker, CancellationToken ct)
    {
        ThrowIfFailing();
        var entry = Profile.GetValueOrDefault(database, [])
            .FirstOrDefault(d => d["command"].AsBsonDocument.GetValue("comment", "") == marker);
        return Task.FromResult<DateTimeOffset?>(entry is null ? null : new DateTimeOffset(entry["ts"].ToUniversalTime()));
    }

    public Task<long?> GetProfileCollectionSizeAsync(string database, CancellationToken ct) => Task.FromResult<long?>(null);
    public Task PingAsync(CancellationToken ct) => Task.CompletedTask;
    public Task<string> GetMongodVersionAsync(CancellationToken ct) => Task.FromResult("9.0.9");
    public Task<bool> IsReplicaSetInitiatedAsync(CancellationToken ct) => Task.FromResult(true);
    public Task<IReadOnlyList<string>> ListUsersAsync(CancellationToken ct) => Task.FromResult<IReadOnlyList<string>>([]);
    public Task SetProfilingAsync(string database, int level, int? slowMs, CancellationToken ct)
    {
        ProfilingLevels[database] = level;
        return Task.CompletedTask;
    }
    public Task ResizeProfileCollectionAsync(string database, long bytes, CancellationToken ct) => Task.CompletedTask;
    public BsonDocument ServerStatus { get; set; } = new();
    public Dictionary<string, BsonDocument> DbStats { get; } = [];
    public Dictionary<string, Exception> DbStatsFailures { get; } = [];

    public Task<BsonDocument> GetServerStatusAsync(CancellationToken ct)
    {
        ThrowIfFailing();
        return Task.FromResult(ServerStatus);
    }

    public Task<BsonDocument> GetDbStatsAsync(string database, CancellationToken ct)
    {
        ThrowIfFailing();
        if (DbStatsFailures.TryGetValue(database, out var failure)) throw failure;
        return Task.FromResult(DbStats.GetValueOrDefault(database) ?? new BsonDocument());
    }
    public Task<IReadOnlyList<BsonDocument>> ListIndexesAsync(string database, string collection, CancellationToken ct) =>
        Task.FromResult<IReadOnlyList<BsonDocument>>([]);
    public Task<IReadOnlyList<BsonDocument>> GetQueryStatsAsync(CancellationToken ct) => Task.FromResult<IReadOnlyList<BsonDocument>>([]);
    public Task SetCacheSizeAsync(long bytes, CancellationToken ct) => Task.CompletedTask;

    public Task DropDatabaseAsync(string database, CancellationToken ct)
    {
        ThrowIfFailing();
        DroppedDatabases.Add(database);
        Collections.Remove(database);
        return Task.CompletedTask;
    }
}
