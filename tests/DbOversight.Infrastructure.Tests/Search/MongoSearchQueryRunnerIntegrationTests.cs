using DbOversight.Core.Models;
using DbOversight.Core.Search;
using DbOversight.Infrastructure.Search;
using MongoDB.Bson;
using MongoDB.Driver;
using SearchIndexType = DbOversight.Core.Models.SearchIndexType;

namespace DbOversight.Infrastructure.Tests.Search;

/// <summary>The Search tester against the real stack, through the same service the page calls.</summary>
[Trait("Category", "Integration")]
public sealed class MongoSearchQueryRunnerIntegrationTests : IAsyncLifetime
{
    private readonly string _db = "it_" + Guid.NewGuid().ToString("N")[..8];
    private MongoClient? _client;

    private MongoClient Client => _client ??= new MongoClient(IntegrationFactAttribute.ConnectionString);
    private MongoSearchIndexCatalog Catalog => new(Client);
    private SearchQueryTester Tester => new(Catalog, new MongoSearchQueryRunner(Client));

    public ValueTask InitializeAsync() => ValueTask.CompletedTask;

    public async ValueTask DisposeAsync()
    {
        if (_client is not null)
        {
            await _client.DropDatabaseAsync(_db);
            _client.Dispose();
        }
    }

    private async Task<SearchIndexInfo> CreateAsync(string name, SearchIndexType type, string definition)
    {
        await Catalog.CreateAsync(_db, "items", new SearchIndexSpec(name, type, definition), CancellationToken.None);
        var deadline = DateTime.UtcNow.AddMinutes(3);
        while (DateTime.UtcNow < deadline)
        {
            var index = (await Catalog.ListAsync(_db, "items", CancellationToken.None)).SingleOrDefault(i => i.Name == name);
            if (index is { Queryable: true, Status: SearchIndexStatus.Ready })
            {
                return index;
            }
            await Task.Delay(500);
        }
        throw new TimeoutException($"{name} never became ready");
    }

    private Task<SearchQueryResult> Run(SearchIndexInfo index, SearchQueryInput input) => Tester.RunAsync(index, input, CancellationToken.None);

    private Task SeedAsync() => Client.GetDatabase(_db).GetCollection<BsonDocument>("items").InsertManyAsync(
        Enumerable.Range(1, 20).Select(i => new BsonDocument
        {
            { "_id", i }, { "title", i % 2 == 0 ? $"blue widget {i}" : $"red gadget {i}" }, { "price", i },
            { "embedding", new BsonArray { Math.Sin(i), Math.Cos(i), 0.5 } },
        }));

    [IntegrationFact]
    public async Task Text_searches_return_scores_highlights_counts_and_timing()
    {
        await SeedAsync();
        var index = await CreateAsync("text", SearchIndexType.Search, """{ "mappings": { "dynamic": true } }""");

        var r = await Run(index, new SearchQueryInput { Text = "gadgt", Fuzzy = true, Limit = 3 });
        Assert.True(r.Succeeded, string.Join(" ", r.Errors));
        Assert.Equal(10, r.MatchCount);
        Assert.Equal(3, r.Hits.Count);
        Assert.True(r.Hits[0].Score > 0);
        Assert.Contains(r.Hits[0].Highlights, h => h.Path == "title" && h.Parts.Any(p => p is { IsHit: true, Text: "gadget" }));
        Assert.NotEmpty(r.Hits[0].ScoreLines);
        Assert.NotEmpty(r.Timing!.Phases);
        Assert.Equal(20, r.Timing.IndexedDocuments);

        var phrase = await Run(index, new SearchQueryInput { Text = "blue widget", Fields = "title", Match = SearchMatch.Phrase });
        Assert.Equal(10, phrase.MatchCount);

        var json = new SearchQueryInput { UseJson = true, Json = """
            { "facet": { "operator": { "range": { "path": "price", "gte": 11 } },
                         "facets": { "p": { "type": "number", "path": "price", "boundaries": [0, 15, 30] } } } }
            """ };
        Assert.Contains("buckets", (await Run(index, json)).MetaJson);

        json.Json = """{ "texxt": {} }""";
        Assert.Contains("operator", Assert.Single((await Run(index, json)).Errors));
    }

    [IntegrationFact]
    public async Task A_static_index_explains_an_empty_result_and_still_searches_without_highlights()
    {
        await SeedAsync();
        var index = await CreateAsync("auto", SearchIndexType.Search,
            """{ "mappings": { "dynamic": false, "fields": { "title": { "type": "autocomplete" } } } }""");

        Assert.Contains((await Run(index, new SearchQueryInput { Text = "blue" })).Notes, n => n.Contains("Try Autocomplete on title"));
        var plain = await Run(index, new SearchQueryInput { Text = "blue", Fields = "title" });
        Assert.True(plain.Succeeded, string.Join(" ", plain.Errors));
        Assert.Contains(plain.Notes, n => n.Contains("cannot highlight"));
        Assert.Equal(10, (await Run(index, new SearchQueryInput { Text = "wid", Fields = "title", Match = SearchMatch.Autocomplete })).MatchCount);
    }

    [IntegrationFact]
    public async Task Vector_searches_find_the_source_document_first()
    {
        // Neither of these can be the "any document" sample: one has no vector, the other has the wrong length.
        await Client.GetDatabase(_db).GetCollection<BsonDocument>("items").InsertManyAsync(
            [new() { { "_id", -2 }, { "embedding", BsonNull.Value } }, new() { { "_id", -1 }, { "embedding", new BsonArray { 1.0, 2.0 } } }]);
        await SeedAsync();
        var index = await CreateAsync("vec", SearchIndexType.VectorSearch,
            """{ "fields": [ { "type": "vector", "path": "embedding", "numDimensions": 3, "similarity": "cosine" } ] }""");

        var r = await Run(index, new SearchQueryInput { VectorPath = "embedding", SimilarToId = "7", Limit = 4 });
        Assert.True(r.Succeeded, string.Join(" ", r.Errors));
        Assert.Equal(4, r.Hits.Count);
        Assert.Equal("7", r.Hits[0].Id);
        Assert.NotNull(r.Timing);

        var any = await Run(index, new SearchQueryInput { VectorPath = "embedding" });
        Assert.True(any.Succeeded, string.Join(" ", any.Errors));
        Assert.Contains("No document", Assert.Single((await Run(index, new SearchQueryInput { VectorPath = "embedding", SimilarToId = "99" })).Errors));
        var wrong = new SearchQueryInput { UseJson = true, Json = """{ "path": "embedding", "queryVector": [1, 2], "numCandidates": 10, "limit": 2 }""" };
        Assert.Contains("3 dimensions", Assert.Single((await Run(index, wrong)).Errors));
    }
}
