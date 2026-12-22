using DbOversight.Core.Models;
using DbOversight.Core.Ports;
using DbOversight.Core.Search;
using MongoDB.Bson;

namespace DbOversight.Core.Tests.Search;

public class SearchQueryTesterTests
{
    private const string Dynamic = """{ "mappings": { "dynamic": true } }""";
    private readonly Catalog _catalog = new();
    private readonly Runner _runner = new();
    private SearchQueryTester Tester => new(_catalog, _runner);

    private SearchIndexInfo Index(string definition = Dynamic, SearchIndexType type = SearchIndexType.Search,
        SearchIndexStatus status = SearchIndexStatus.Ready, bool queryable = true)
    {
        var index = new SearchIndexInfo("shop", "products", "idx", type, status, queryable, definition);
        _catalog.Indexes = [index];
        return index;
    }

    private Task<SearchQueryResult> Run(SearchIndexInfo index, SearchQueryInput? input = null) =>
        Tester.RunAsync(index, input ?? new SearchQueryInput { Text = "blue" }, CancellationToken.None);

    [Fact]
    public async Task A_search_returns_hits_count_and_timing()
    {
        _runner.Run = new SearchRun([new(new BsonDocument("_id", 1), 1.5)], BsonDocument.Parse("""{ "count": { "total": 7 } }"""), TimeSpan.FromMilliseconds(4));
        _runner.Explain = BsonDocument.Parse("""{ "stages": [ { "x": { "explain": { "collectors": { "allCollectorStats": { "millisElapsed": 3 } } } } } ] }""");

        var r = await Run(Index());

        Assert.True(r.Succeeded);
        Assert.Equal(7, r.MatchCount);
        Assert.False(r.MatchCountIsLowerBound);
        Assert.Equal(1.5, Assert.Single(r.Hits).Score);
        Assert.Equal(3, Assert.Single(r.Timing!.Phases).Milliseconds);
        Assert.Null(r.MetaJson);
        Assert.Empty(r.Notes);
        Assert.Equal(("shop", "products", 10), (_runner.Requests[0].Database, _runner.Requests[0].Collection, _runner.Requests[0].Limit));
    }

    [Fact]
    public async Task A_deleted_index_is_an_error_because_the_server_would_just_return_nothing()
    {
        var index = Index();
        _catalog.Indexes = [];
        Assert.Contains("no longer exists", Assert.Single((await Run(index)).Errors));
        Assert.Empty(_runner.Requests);
    }

    [Fact]
    public async Task An_index_that_is_not_queryable_is_refused_with_its_status()
    {
        var r = await Run(Index(status: SearchIndexStatus.Pending, queryable: false));
        Assert.Contains("PENDING", Assert.Single(r.Errors));
    }

    [Fact]
    public async Task A_rebuilding_index_is_searched_with_a_warning() =>
        Assert.Contains((await Run(Index(status: SearchIndexStatus.Building))).Notes, n => n.Contains("BUILDING"));

    [Fact]
    public async Task Server_errors_lose_their_wrapping()
    {
        _runner.Failures.Enqueue(new Exception("Executor error on namespace: a.b :: caused by :: vector field is indexed with 3 dimensions but queried with 2"));
        Assert.Equal("vector field is indexed with 3 dimensions but queried with 2", Assert.Single((await Run(Index())).Errors));
    }

    [Fact]
    public async Task The_form_retries_without_highlights_when_the_field_cannot_give_them()
    {
        _runner.Failures.Enqueue(new Exception("Highlights cannot be generated. Path: \"name\" is not stored statically or dynamically indexed."));
        var r = await Run(Index());
        Assert.True(r.Succeeded);
        Assert.DoesNotContain("highlight", r.StageJson);
        Assert.Contains(r.Notes, n => n.Contains("cannot highlight"));
    }

    [Fact]
    public async Task Hand_written_json_is_never_changed_behind_the_users_back()
    {
        _runner.Failures.Enqueue(new Exception("Highlights cannot be generated."));
        var json = """{ "text": { "query": "a", "path": "b" }, "highlight": { "path": "b" } }""";
        Assert.False((await Run(Index(), new SearchQueryInput { UseJson = true, Json = json })).Succeeded);
        Assert.Single(_runner.Requests);
    }

    [Fact]
    public async Task Results_survive_a_failed_explain()
    {
        _runner.ExplainFailure = new Exception("no explain");
        var r = await Run(Index());
        Assert.True(r.Succeeded);
        Assert.Null(r.Timing);
        Assert.Contains(r.Notes, n => n.Contains("no explain"));
    }

    [Theory]
    [InlineData("""{ "mappings": { "fields": { "name": { "type": "autocomplete" } } } }""", "Try Autocomplete on name")]
    [InlineData("""{ "mappings": { "fields": { "price": { "type": "number" } } } }""", "no text fields")]
    [InlineData("""{ "mappings": { "fields": { "name": { "type": "string" } } } }""", "only these text fields: name")]
    public async Task No_matches_are_explained_from_the_index_definition(string definition, string expected)
    {
        var r = await Run(Index(definition));
        Assert.Equal(0, r.MatchCount);
        Assert.Contains(expected, Assert.Single(r.Notes));
    }

    [Fact]
    public async Task An_empty_index_and_dropped_matches_are_pointed_out()
    {
        _runner.Explain = BsonDocument.Parse("""
            { "stages": [ { "x": { "explain": { "metadata": { "lucene": { "totalDocs": 0 } } } } },
                          { "$_internalSearchIdLookup": { "numDocsFilteredByIdLookup": 2 } } ] }
            """);
        var notes = (await Run(Index())).Notes;
        Assert.Contains(notes, n => n.StartsWith("2 matches were dropped"));
        Assert.Contains(notes, n => n.Contains("holds no documents"));
    }

    [Fact]
    public async Task Facets_and_lower_bound_counts_are_passed_on()
    {
        _runner.Run = new SearchRun([new(new BsonDocument("_id", 1), 1)],
            BsonDocument.Parse("""{ "count": { "lowerBound": 1001 }, "facet": { "c": { "buckets": [] } } }"""), TimeSpan.Zero);
        var r = await Run(Index());
        Assert.True(r.MatchCountIsLowerBound);
        Assert.Equal(1001, r.MatchCount);
        Assert.Contains("buckets", r.MetaJson);
    }

    [Fact]
    public async Task A_vector_search_uses_a_documents_vector_and_hides_it_in_the_shown_stage()
    {
        _runner.Sample = new SampleVector(5, new BsonArray(Enumerable.Repeat(0.5, 100)));
        var r = await Run(Index("{}", SearchIndexType.VectorSearch), new SearchQueryInput { VectorPath = "emb", SimilarToId = "5" });
        Assert.True(r.Succeeded);
        Assert.Equal("$vectorSearch", r.StageName);
        Assert.Equal(100, _runner.Requests[0].Stage["queryVector"].AsBsonArray.Count);
        Assert.Contains("[100 numbers]", r.StageJson);
        Assert.Null(r.MatchCount);
        Assert.Contains("document 5", r.Notes[0]);
    }

    [Theory]
    [InlineData("", "", "Enter the vector field")]
    [InlineData("emb", "", "No document in shop.products")]
    [InlineData("emb", "9", "No document with _id 9")]
    public async Task Missing_vectors_are_explained(string path, string id, string expected)
    {
        var r = await Run(Index("{}", SearchIndexType.VectorSearch), new SearchQueryInput { VectorPath = path, SimilarToId = id });
        Assert.Contains(expected, Assert.Single(r.Errors));
    }

    [Fact]
    public async Task The_form_can_be_turned_into_json_or_says_what_is_missing()
    {
        var errors = new List<string>();
        Assert.Contains("\"blue\"", await Tester.ToJsonAsync(Index(), new SearchQueryInput { Text = "blue" }, errors, CancellationToken.None));
        Assert.Empty(errors);
        Assert.Null(await Tester.ToJsonAsync(Index(), new SearchQueryInput(), errors, CancellationToken.None));
        Assert.Single(errors);

        _runner.SampleFailure = new Exception("down");
        errors.Clear();
        Assert.Null(await Tester.ToJsonAsync(Index("{}", SearchIndexType.VectorSearch), new SearchQueryInput { VectorPath = "e" }, errors, CancellationToken.None));
        Assert.Equal(["down"], errors);
    }

    [Theory]
    [InlineData(0, 10)]
    [InlineData(1, 1)]
    [InlineData(10, 10)]
    [InlineData(5000, SearchQueryInput.MaxLimit)]
    public void The_number_of_results_is_capped(int asked, int expected) =>
        Assert.Equal(expected, new SearchQueryInput { Limit = asked }.EffectiveLimit);

    [Fact]
    public void An_index_listed_on_a_view_and_its_collection_is_recognised_by_its_id()
    {
        var onCollection = Index() with { Id = "1" };
        var onView = onCollection with { Collection = "view" };
        var other = onCollection with { Name = "b", Id = "2" };
        Assert.Equal(["shop.view"], SearchQueryTester.AlsoListedOn(onCollection, [onCollection, onView, other]));
        Assert.Empty(SearchQueryTester.AlsoListedOn(other, [onCollection, onView, other]));
        Assert.Empty(SearchQueryTester.AlsoListedOn(onView with { Id = null }, [onCollection with { Id = null }]));
    }

    [Fact]
    public async Task Indexes_come_from_the_catalog()
    {
        var index = Index();
        Assert.Equal([index], (await Tester.ListIndexesAsync(CancellationToken.None)).Indexes);
    }

    private sealed class Catalog : ISearchIndexCatalog
    {
        public IReadOnlyList<SearchIndexInfo> Indexes { get; set; } = [];
        public Task<IReadOnlyList<SearchIndexInfo>> ListAsync(string database, string collection, CancellationToken ct) => Task.FromResult(Indexes);
        public Task<SearchIndexListing> ListAllAsync(CancellationToken ct) => Task.FromResult(new SearchIndexListing(Indexes, []));
        public Task<IReadOnlyList<MongoNamespace>> ListCollectionsAsync(CancellationToken ct) => throw new NotSupportedException();
        public Task CreateAsync(string database, string collection, SearchIndexSpec spec, CancellationToken ct) => throw new NotSupportedException();
        public Task UpdateAsync(string database, string collection, SearchIndexSpec spec, CancellationToken ct) => throw new NotSupportedException();
        public Task DropAsync(string database, string collection, string name, CancellationToken ct) => throw new NotSupportedException();
    }

    private sealed class Runner : ISearchQueryRunner
    {
        public SearchRun Run { get; set; } = new([], null, TimeSpan.Zero);
        public BsonDocument Explain { get; set; } = [];
        public SampleVector? Sample { get; set; }
        public Queue<Exception> Failures { get; } = new();
        public Exception? ExplainFailure { get; set; }
        public Exception? SampleFailure { get; set; }
        public List<SearchQueryRequest> Requests { get; } = [];

        public Task<SearchRun> RunAsync(SearchQueryRequest request, CancellationToken ct)
        {
            Requests.Add(request);
            return Failures.TryDequeue(out var e) ? Task.FromException<SearchRun>(e) : Task.FromResult(Run);
        }

        public Task<BsonDocument> ExplainAsync(SearchQueryRequest request, CancellationToken ct) =>
            ExplainFailure is { } e ? Task.FromException<BsonDocument>(e) : Task.FromResult(Explain);

        public Task<SampleVector?> FindVectorAsync(string database, string collection, string path, int? dimensions, IReadOnlyList<BsonValue> ids, CancellationToken ct) =>
            SampleFailure is { } e ? Task.FromException<SampleVector?>(e) : Task.FromResult(Sample);
    }
}
