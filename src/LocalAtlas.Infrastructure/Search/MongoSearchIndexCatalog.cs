using LocalAtlas.Core.Models;
using LocalAtlas.Core.Ports;
using MongoDB.Bson;
using MongoDB.Driver;
using DriverSearchIndexType = MongoDB.Driver.SearchIndexType;

namespace LocalAtlas.Infrastructure.Search;

/// <summary>Search index commands through MongoDB.Driver. mongod forwards them to mongot.</summary>
public sealed class MongoSearchIndexCatalog(IMongoClient client) : ISearchIndexCatalog
{
    private const int NamespaceNotFound = 26;
    private const int NamespaceExists = 48;
    private static readonly HashSet<string> SystemDatabases = new(StringComparer.Ordinal) { "admin", "local", "config" };

    public async Task<IReadOnlyList<SearchIndexInfo>> ListAsync(string database, string collection, CancellationToken ct)
    {
        try
        {
            var cursor = await Collection(database, collection).SearchIndexes.ListAsync(cancellationToken: ct);
            var docs = await cursor.ToListAsync(ct);
            return docs.Select(d => SearchIndexDocumentMapper.Map(database, collection, d)).ToList();
        }
        catch (MongoCommandException e) when (e.Code == NamespaceNotFound)
        {
            return []; // dropped while we were listing
        }
    }

    public async Task<SearchIndexListing> ListAllAsync(CancellationToken ct)
    {
        var namespaces = await ListCollectionsAsync(ct);
        var results = new List<SearchIndexInfo>[namespaces.Count];
        var failures = new string?[namespaces.Count];
        await Parallel.ForEachAsync(
            Enumerable.Range(0, namespaces.Count),
            new ParallelOptions { MaxDegreeOfParallelism = 8, CancellationToken = ct },
            async (i, token) =>
            {
                try
                {
                    results[i] = [.. await ListAsync(namespaces[i].Database, namespaces[i].Collection, token)];
                }
                catch (MongoException e)
                {
                    results[i] = [];
                    failures[i] = $"Could not list search indexes on {namespaces[i]}: {e.Message}";
                }
            });
        return new SearchIndexListing(results.SelectMany(r => r).ToList(), failures.OfType<string>().ToList());
    }

    public async Task<IReadOnlyList<MongoNamespace>> ListCollectionsAsync(CancellationToken ct)
    {
        var dbCursor = await client.ListDatabaseNamesAsync(ct);
        var databases = (await dbCursor.ToListAsync(ct)).Where(d => !SystemDatabases.Contains(d)).Order(StringComparer.Ordinal);
        var result = new List<MongoNamespace>();
        foreach (var db in databases)
        {
            foreach (var name in await CollectionNamesAsync(db, filter: null, ct))
            {
                result.Add(new MongoNamespace(db, name));
            }
        }
        return result;
    }

    public async Task CreateAsync(string database, string collection, SearchIndexSpec spec, CancellationToken ct)
    {
        await EnsureCollectionAsync(database, collection, ct);
        var model = new CreateSearchIndexModel(spec.Name, ToDriver(spec.Type), BsonDocument.Parse(spec.DefinitionJson));
        await Collection(database, collection).SearchIndexes.CreateOneAsync(model, ct);
    }

    public Task UpdateAsync(string database, string collection, SearchIndexSpec spec, CancellationToken ct) =>
        Collection(database, collection).SearchIndexes.UpdateAsync(spec.Name, BsonDocument.Parse(spec.DefinitionJson), ct);

    public Task DropAsync(string database, string collection, string name, CancellationToken ct) =>
        Collection(database, collection).SearchIndexes.DropOneAsync(name, ct);

    private IMongoCollection<BsonDocument> Collection(string database, string collection) =>
        client.GetDatabase(database).GetCollection<BsonDocument>(collection);

    /// <summary>Collections and views (mongot accepts indexes on views). Time series collections are left out.</summary>
    private async Task<List<string>> CollectionNamesAsync(string database, string? filter, CancellationToken ct)
    {
        var query = new BsonDocument("type", new BsonDocument("$in", new BsonArray { "collection", "view" }));
        if (filter is not null)
        {
            query["name"] = filter;
        }
        var cursor = await client.GetDatabase(database).ListCollectionNamesAsync(new ListCollectionNamesOptions { Filter = query }, ct);
        return (await cursor.ToListAsync(ct))
            .Where(n => !n.StartsWith("system.", StringComparison.Ordinal))
            .Order(StringComparer.Ordinal)
            .ToList();
    }

    private async Task EnsureCollectionAsync(string database, string collection, CancellationToken ct)
    {
        if ((await CollectionNamesAsync(database, collection, ct)).Count > 0)
        {
            return;
        }
        try
        {
            await client.GetDatabase(database).CreateCollectionAsync(collection, cancellationToken: ct);
        }
        catch (MongoCommandException e) when (e.Code == NamespaceExists)
        {
            // Created in the meantime, or it is a view; the create call reports the latter.
        }
    }

    private static DriverSearchIndexType ToDriver(Core.Models.SearchIndexType type) =>
        type == Core.Models.SearchIndexType.VectorSearch ? DriverSearchIndexType.VectorSearch : DriverSearchIndexType.Search;
}
