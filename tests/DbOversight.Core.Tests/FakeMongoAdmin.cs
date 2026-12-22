using DbOversight.Core.Indexes;
using DbOversight.Core.Models;
using DbOversight.Core.Ports;
using DbOversight.Core.QueryCheck;
using MongoDB.Bson;

namespace DbOversight.Core.Tests;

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

    /// <summary>When set, the next index listing waits for it, then returns what was there when it was asked.</summary>
    public TaskCompletionSource? SlowIndexStats { get; set; }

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

    public async Task<IReadOnlyList<BsonDocument>> GetIndexStatsAsync(string database, string collection, CancellationToken ct)
    {
        ThrowIfFailing();
        var stats = IndexStats.GetValueOrDefault($"{database}.{collection}", []).Select(i => i.DeepClone().AsBsonDocument).ToList();
        if (SlowIndexStats is { } slow)
        {
            SlowIndexStats = null;
            await slow.Task;
        }
        return stats;
    }

    /// <summary>Thrown by the calls that change an index, while reads keep working.</summary>
    public Exception? ChangeFailure { get; set; }

    /// <summary>When set, an index build waits for it.</summary>
    public TaskCompletionSource? Building { get; set; }

    public async Task CreateIndexAsync(string database, string collection, string name, IReadOnlyList<IndexKey> keys, CancellationToken ct)
    {
        ThrowIfFailing();
        if (Building is { } building) await building.Task;
        if (ChangeFailure is not null) throw ChangeFailure;
        var key = new BsonDocument(keys.Select(k => new BsonElement(k.Field, int.Parse(k.Kind))));
        IndexStats[$"{database}.{collection}"].Add(new BsonDocument
        {
            ["name"] = name, ["key"] = key, ["accesses"] = new BsonDocument { ["ops"] = 0L, ["since"] = DateTime.UnixEpoch },
            ["spec"] = new BsonDocument { ["key"] = key, ["name"] = name },
        });
    }

    public Task SetIndexHiddenAsync(string database, string collection, string name, bool hidden, CancellationToken ct)
    {
        ThrowIfFailing();
        if (ChangeFailure is not null) throw ChangeFailure;
        var index = IndexStats[$"{database}.{collection}"].Single(i => i["name"] == name);
        index["spec"]["hidden"] = hidden;
        index["accesses"]["ops"] = 0L;
        return Task.CompletedTask;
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
            AddProfile(database, $$"""{"op":"query","ns":"{{database}}.db_oversight_marker","command":{"find":"db_oversight_marker","comment":"{{marker}}"},"appName":"DbOversight","ts":{"$date":"{{Now:yyyy-MM-ddTHH:mm:ss.fffZ}}"} }""");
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
