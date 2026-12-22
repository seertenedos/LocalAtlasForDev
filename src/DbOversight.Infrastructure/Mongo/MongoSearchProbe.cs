using DbOversight.Core.Ports;
using DbOversight.Core.Setup;
using MongoDB.Bson;
using MongoDB.Driver;
using static DbOversight.Infrastructure.Mongo.MongoErrors;

namespace DbOversight.Infrastructure.Mongo;

/// <summary>Creates, queries and drops a tiny search index in a scratch database (see <see cref="ISearchProbe"/>).</summary>
public sealed class MongoSearchProbe(IMongoClient client, SetupOptions options) : ISearchProbe
{
    public const string IndexName = "db_oversight_probe";
    public const string Word = "dboversightprobe";

    private IMongoCollection<BsonDocument> Collection =>
        client.GetDatabase(options.ProbeDatabase).GetCollection<BsonDocument>("probe");

    public Task PrepareAsync(CancellationToken ct) => Guard(async () =>
    {
        var doc = new BsonDocument { ["_id"] = "probe", ["text"] = $"{Word} round trip" };
        await Collection.ReplaceOneAsync(new BsonDocument("_id", "probe"), doc, new ReplaceOptions { IsUpsert = true }, ct);
        if (!await ExistsAsync(ct))
        {
            var definition = new BsonDocument("mappings", new BsonDocument("dynamic", true));
            await Collection.SearchIndexes.CreateOneAsync(new CreateSearchIndexModel(IndexName, definition), ct);
        }
    });

    public Task<bool> IsQueryableAsync(CancellationToken ct) => Guard(async () =>
    {
        var index = await FindAsync(ct);
        return index is not null && index.TryGetValue("queryable", out var q) && q.ToBoolean();
    });

    public Task<int> QueryAsync(CancellationToken ct) => Guard(async () =>
    {
        var search = new BsonDocument("$search", new BsonDocument
        {
            ["index"] = IndexName,
            ["text"] = new BsonDocument { ["query"] = Word, ["path"] = "text" },
        });
        var pipeline = PipelineDefinition<BsonDocument, BsonDocument>.Create(search);
        using var cursor = await Collection.AggregateAsync(pipeline, cancellationToken: ct);
        return (await cursor.ToListAsync(ct)).Count;
    });

    // Drop the index explicitly first: mongot removes it asynchronously after a dropDatabase.
    public Task CleanupAsync(CancellationToken ct) => Guard(async () =>
    {
        if (await ExistsAsync(ct))
        {
            await Collection.SearchIndexes.DropOneAsync(IndexName, ct);
        }
        await client.DropDatabaseAsync(options.ProbeDatabase, ct);
    });

    private async Task<bool> ExistsAsync(CancellationToken ct) => await FindAsync(ct) is not null;

    private async Task<BsonDocument?> FindAsync(CancellationToken ct)
    {
        using var cursor = await Collection.SearchIndexes.ListAsync(IndexName, cancellationToken: ct);
        return (await cursor.ToListAsync(ct)).FirstOrDefault();
    }
}
