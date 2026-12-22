using DbOversight.Core.Models;
using DbOversight.Core.Search;
using DbOversight.Infrastructure.Search;
using MongoDB.Bson;
using MongoDB.Driver;
using SearchIndexType = DbOversight.Core.Models.SearchIndexType;

namespace DbOversight.Infrastructure.Tests.Search;

/// <summary>Against the real atlas-local stack. Each test uses its own database and drops it afterwards.</summary>
[Trait("Category", "Integration")]
public sealed class MongoSearchIndexCatalogIntegrationTests : IAsyncLifetime
{
    private static readonly TimeSpan BuildTimeout = TimeSpan.FromMinutes(3);
    private readonly string _db = "it_" + Guid.NewGuid().ToString("N")[..8];
    private MongoClient? _client;

    private MongoClient Client => _client ??= new MongoClient(IntegrationFactAttribute.ConnectionString);
    private MongoSearchIndexCatalog Catalog => new(Client);

    public ValueTask InitializeAsync() => ValueTask.CompletedTask;

    public async ValueTask DisposeAsync()
    {
        if (_client is not null)
        {
            await _client.DropDatabaseAsync(_db);
            _client.Dispose();
        }
    }

    private async Task SeedAsync(string collection)
    {
        var docs = Enumerable.Range(1, 20).Select(i => new BsonDocument
        {
            { "_id", i }, { "title", $"widget {i}" }, { "category", i % 2 == 0 ? "even" : "odd" },
            { "embedding", new BsonArray { i * 0.1, i * 0.2, i * 0.3 } },
        });
        await Client.GetDatabase(_db).GetCollection<BsonDocument>(collection).InsertManyAsync(docs);
    }

    private async Task<SearchIndexInfo> WaitForAsync(string collection, string name, Func<SearchIndexInfo?, bool> done)
    {
        var deadline = DateTime.UtcNow + BuildTimeout;
        SearchIndexInfo? last = null;
        while (DateTime.UtcNow < deadline)
        {
            last = (await Catalog.ListAsync(_db, collection, CancellationToken.None)).SingleOrDefault(i => i.Name == name);
            if (done(last))
            {
                return last!;
            }
            await Task.Delay(1000);
        }
        throw new TimeoutException($"{name}: last status {last?.Status.ToString() ?? "absent"}");
    }

    [IntegrationFact]
    public async Task Create_list_update_and_drop_a_search_index()
    {
        await SeedAsync("items");
        var create = new SearchIndexSpec("default", SearchIndexType.Search, """{ "mappings": { "dynamic": true } }""");
        await Catalog.CreateAsync(_db, "items", create, CancellationToken.None);

        var ready = await WaitForAsync("items", "default", i => i is { Status: SearchIndexStatus.Ready, Queryable: true });
        Assert.False(string.IsNullOrEmpty(ready.Id));
        Assert.Contains((await Catalog.ListAllAsync(CancellationToken.None)).Indexes, i => i.Database == _db && i.Name == "default");
        Assert.Contains(new MongoNamespace(_db, "items"), await Catalog.ListCollectionsAsync(CancellationToken.None));

        var updated = """{ "mappings": { "dynamic": false, "fields": { "title": { "type": "string" } } } }""";
        await Catalog.UpdateAsync(_db, "items", create with { DefinitionJson = updated }, CancellationToken.None);
        var after = await WaitForAsync("items", "default", i => i?.DefinitionJson.Contains("title") == true);
        Assert.False(BsonDocument.Parse(after.DefinitionJson)["mappings"]["dynamic"].AsBoolean);

        await Catalog.DropAsync(_db, "items", "default", CancellationToken.None);
        await WaitForAsync("items", "default", i => i is null);
    }

    [IntegrationFact]
    public async Task Every_template_is_accepted_by_mongot()
    {
        await SeedAsync("items");
        foreach (var t in SearchIndexTemplates.All)
        {
            await Catalog.CreateAsync(_db, "items", new SearchIndexSpec("t_" + t.Key, t.Type, t.DefinitionJson), CancellationToken.None);
        }
        foreach (var t in SearchIndexTemplates.All)
        {
            var info = await WaitForAsync("items", "t_" + t.Key, i => i is { Status: SearchIndexStatus.Ready or SearchIndexStatus.Failed });
            Assert.True(info.Status == SearchIndexStatus.Ready, $"{t.Key}: {info.Status} {info.StatusMessage}");
            Assert.Equal(t.Type, info.Type);
        }
    }

    [IntegrationFact]
    public async Task Creating_on_a_missing_collection_creates_the_collection()
    {
        await Catalog.CreateAsync(_db, "later", new SearchIndexSpec("default", SearchIndexType.Search, """{ "mappings": { "dynamic": true } }"""), CancellationToken.None);
        Assert.Contains(new MongoNamespace(_db, "later"), await Catalog.ListCollectionsAsync(CancellationToken.None));
        await WaitForAsync("later", "default", i => i is not null);
    }

    [IntegrationFact]
    public async Task Server_rejections_surface_as_exceptions_with_the_server_message()
    {
        await SeedAsync("items");
        var spec = new SearchIndexSpec("dup", SearchIndexType.Search, """{ "mappings": { "dynamic": true } }""");
        await Catalog.CreateAsync(_db, "items", spec, CancellationToken.None);
        // An identical re-create is a silent no-op in mongot; only a different definition under the same name is rejected.
        var different = spec with { DefinitionJson = """{ "mappings": { "dynamic": false, "fields": { "title": { "type": "string" } } } }""" };
        var e = await Assert.ThrowsAnyAsync<MongoException>(() => Catalog.CreateAsync(_db, "items", different, CancellationToken.None));
        Assert.False(string.IsNullOrWhiteSpace(e.Message));
    }

    [IntegrationFact]
    public async Task Search_index_on_a_view_is_listed()
    {
        await SeedAsync("items");
        await Client.GetDatabase(_db).CreateViewAsync<BsonDocument, BsonDocument>("items_view", "items",
            // mongot only accepts views whose $match uses $expr.
            new EmptyPipelineDefinition<BsonDocument>().Match(BsonDocument.Parse("""{ "$expr": { "$eq": ["$category", "even"] } }""")));
        Assert.Contains(new MongoNamespace(_db, "items_view"), await Catalog.ListCollectionsAsync(CancellationToken.None));
        await Catalog.CreateAsync(_db, "items_view", new SearchIndexSpec("default", SearchIndexType.Search, """{ "mappings": { "dynamic": true } }"""), CancellationToken.None);
        await WaitForAsync("items_view", "default", i => i is not null);
        Assert.Contains((await Catalog.ListAllAsync(CancellationToken.None)).Indexes, i => i.Database == _db && i.Collection == "items_view");
    }

    [IntegrationFact]
    public async Task Disk_probe_reads_the_data_filesystem()
    {
        var usage = await new MongoDiskUsageProbe(Client).ReadAsync(CancellationToken.None);
        Assert.NotNull(usage);
        Assert.True(usage!.Value.TotalBytes > 0);
        Assert.InRange(usage.Value.UsedPercent, 0, 100);
    }
}
