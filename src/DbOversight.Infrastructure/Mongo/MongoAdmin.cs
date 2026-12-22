using DbOversight.Core.Indexes;
using DbOversight.Core.Models;
using DbOversight.Core.Ports;
using DbOversight.Core.QueryCheck;
using MongoDB.Bson;
using MongoDB.Bson.IO;
using MongoDB.Driver;
using static DbOversight.Infrastructure.Mongo.MongoErrors;

namespace DbOversight.Infrastructure.Mongo;

/// <summary>IMongoAdmin over MongoDB.Driver. Thin on purpose: decisions live in Core.</summary>
public sealed class MongoAdmin(IMongoClient client, MongoOptions options) : IMongoAdmin
{
    private const int NamespaceNotFound = 26;
    private IMongoDatabase Admin => client.GetDatabase("admin");

    private Task<BsonDocument> RunAsync(IMongoDatabase db, BsonDocument command, CancellationToken ct) =>
        Guard(() => db.RunCommandAsync<BsonDocument>(command, cancellationToken: ct));

    public Task PingAsync(CancellationToken ct) => RunAsync(Admin, new("ping", 1), ct);

    public async Task<string> GetMongodVersionAsync(CancellationToken ct) =>
        (await RunAsync(Admin, new("buildInfo", 1), ct))["version"].AsString;

    // hello reports setName only once the replica set is initiated.
    public async Task<bool> IsReplicaSetInitiatedAsync(CancellationToken ct) =>
        (await RunAsync(Admin, new("hello", 1), ct)).Contains("setName");

    public async Task<IReadOnlyList<string>> ListUsersAsync(CancellationToken ct) =>
        (await RunAsync(Admin, new("usersInfo", 1), ct))["users"].AsBsonArray
            .Select(u => u["user"].AsString).ToArray();

    public Task<IReadOnlyList<string>> ListDatabasesAsync(CancellationToken ct) =>
        Guard<IReadOnlyList<string>>(async () => await (await client.ListDatabaseNamesAsync(ct)).ToListAsync(ct));

    public Task<IReadOnlyList<string>> ListCollectionsAsync(string database, CancellationToken ct) =>
        Guard<IReadOnlyList<string>>(async () =>
        {
            var filter = new BsonDocument("type", "collection");
            using var cursor = await client.GetDatabase(database)
                .ListCollectionNamesAsync(new ListCollectionNamesOptions { Filter = filter }, ct);
            return (await cursor.ToListAsync(ct)).Where(n => !n.StartsWith("system.", StringComparison.Ordinal)).Order().ToArray();
        });

    public Task<IReadOnlyList<ViewDefinition>> ListViewsAsync(string database, CancellationToken ct) =>
        Guard<IReadOnlyList<ViewDefinition>>(async () =>
        {
            var filter = new BsonDocument("type", "view");
            using var cursor = await client.GetDatabase(database).ListCollectionsAsync(new ListCollectionsOptions { Filter = filter }, ct);
            return (await cursor.ToListAsync(ct)).Select(v => new ViewDefinition(
                v["name"].AsString, v["options"]["viewOn"].AsString,
                v["options"]["pipeline"].ToJson(new JsonWriterSettings { OutputMode = JsonOutputMode.RelaxedExtendedJson }))).ToArray();
        });

    public async Task<ProfilingStatus> GetProfilingStatusAsync(string database, CancellationToken ct)
    {
        var r = await RunAsync(client.GetDatabase(database), new("profile", -1), ct);
        return new ProfilingStatus(r["was"].ToInt32(), r["slowms"].ToInt32());
    }

    public Task SetProfilingAsync(string database, int level, int? slowMs, CancellationToken ct)
    {
        var command = new BsonDocument("profile", level);
        if (slowMs is { } ms)
        {
            command["slowms"] = ms;
        }
        return RunAsync(client.GetDatabase(database), command, ct);
    }

    public Task<long?> GetProfileCollectionSizeAsync(string database, CancellationToken ct) =>
        Guard<long?>(async () =>
        {
            var db = client.GetDatabase(database);
            var filter = new BsonDocument("name", "system.profile");
            using var cursor = await db.ListCollectionsAsync(new ListCollectionsOptions { Filter = filter }, ct);
            var info = await cursor.FirstOrDefaultAsync(ct);
            if (info is null || !info.TryGetValue("options", out var o) || !o.AsBsonDocument.TryGetValue("size", out var size))
            {
                return null;
            }
            return size.ToInt64();
        });

    public async Task ResizeProfileCollectionAsync(string database, long bytes, CancellationToken ct)
    {
        var db = client.GetDatabase(database);
        var previous = await GetProfilingStatusAsync(database, ct);
        await SetProfilingAsync(database, 0, null, ct);
        try
        {
            await Guard(async () =>
            {
                try
                {
                    await db.DropCollectionAsync("system.profile", ct);
                }
                catch (MongoCommandException e) when (e.Code == NamespaceNotFound)
                {
                }
                await db.CreateCollectionAsync("system.profile", new CreateCollectionOptions { Capped = true, MaxSize = bytes }, ct);
            });
        }
        finally
        {
            if (previous.Level != 0)
            {
                await SetProfilingAsync(database, previous.Level, null, ct);
            }
        }
    }

    public Task<IReadOnlyList<BsonDocument>> ReadProfileAsync(string database, DateTimeOffset? from, int limit, CancellationToken ct) =>
        Guard<IReadOnlyList<BsonDocument>>(async () =>
        {
            var filter = new BsonDocument("appName", new BsonDocument("$ne", options.ApplicationName));
            if (from is { } f)
            {
                filter["ts"] = new BsonDocument("$gte", f.UtcDateTime);
            }
            // A capped collection's natural order is insertion order, which is ts order.
            return await client.GetDatabase(database).GetCollection<BsonDocument>("system.profile")
                .Find(filter).Sort(new BsonDocument("$natural", 1)).Limit(limit).ToListAsync(ct);
        });

    public Task WriteProfileMarkerAsync(string database, string marker, CancellationToken ct) =>
        // The collection does not exist, so the query costs nothing, and it is profiled all the same.
        RunAsync(client.GetDatabase(database), new BsonDocument { ["find"] = "db_oversight_marker", ["limit"] = 1, ["comment"] = marker }, ct);

    public Task<DateTimeOffset?> FindProfileMarkerAsync(string database, string marker, CancellationToken ct) =>
        Guard<DateTimeOffset?>(async () =>
        {
            // Newest first, because the marker is usually recent.
            var entry = await client.GetDatabase(database).GetCollection<BsonDocument>("system.profile")
                .Find(new BsonDocument("command.comment", marker)).Sort(new BsonDocument("$natural", -1)).Limit(1).FirstOrDefaultAsync(ct);
            return entry is null ? null : new DateTimeOffset(entry["ts"].ToUniversalTime());
        });

    public Task<BsonDocument> GetServerStatusAsync(CancellationToken ct) => RunAsync(Admin, new("serverStatus", 1), ct);

    public Task<BsonDocument> GetDbStatsAsync(string database, CancellationToken ct) =>
        RunAsync(client.GetDatabase(database), new("dbStats", 1), ct);

    public Task<IReadOnlyList<BsonDocument>> ListIndexesAsync(string database, string collection, CancellationToken ct) =>
        Guard<IReadOnlyList<BsonDocument>>(async () =>
        {
            using var cursor = await Collection(database, collection).Indexes.ListAsync(ct);
            return await cursor.ToListAsync(ct);
        });

    public Task<IReadOnlyList<BsonDocument>> GetIndexStatsAsync(string database, string collection, CancellationToken ct) =>
        Guard<IReadOnlyList<BsonDocument>>(async () =>
        {
            var pipeline = PipelineDefinition<BsonDocument, BsonDocument>.Create(new BsonDocument("$indexStats", new BsonDocument()));
            using var cursor = await Collection(database, collection).AggregateAsync(pipeline, cancellationToken: ct);
            return await cursor.ToListAsync(ct);
        });

    public Task CreateIndexAsync(string database, string collection, string name, IReadOnlyList<IndexKey> keys, CancellationToken ct)
    {
        var key = new BsonDocument(keys.Select(k => new BsonElement(k.Field, k.IsOrdered ? (k.Kind == "-1" ? -1 : 1) : k.Kind)));
        return RunAsync(client.GetDatabase(database), new BsonDocument
        {
            ["createIndexes"] = collection,
            ["indexes"] = new BsonArray { new BsonDocument { ["key"] = key, ["name"] = name } },
        }, ct);
    }

    public Task SetIndexHiddenAsync(string database, string collection, string name, bool hidden, CancellationToken ct) =>
        RunAsync(client.GetDatabase(database), new BsonDocument
        {
            ["collMod"] = collection,
            ["index"] = new BsonDocument { ["name"] = name, ["hidden"] = hidden },
        }, ct);

    public Task<IReadOnlyList<BsonDocument>> GetQueryStatsAsync(CancellationToken ct) =>
        Guard<IReadOnlyList<BsonDocument>>(async () =>
        {
            var pipeline = PipelineDefinition<NoPipelineInput, BsonDocument>.Create(new BsonDocument("$queryStats", new BsonDocument()));
            using var cursor = await Admin.AggregateAsync(pipeline, cancellationToken: ct);
            return await cursor.ToListAsync(ct);
        });

    public Task SetCacheSizeAsync(long bytes, CancellationToken ct) =>
        RunAsync(Admin, new BsonDocument { ["setParameter"] = 1, ["wiredTigerEngineRuntimeConfig"] = $"cache_size={bytes}" }, ct);

    public Task DropDatabaseAsync(string database, CancellationToken ct) =>
        RunAsync(client.GetDatabase(database), new BsonDocument("dropDatabase", 1), ct);

    private IMongoCollection<BsonDocument> Collection(string database, string collection) =>
        client.GetDatabase(database).GetCollection<BsonDocument>(collection);
}
