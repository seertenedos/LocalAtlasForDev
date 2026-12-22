using Bunit;
using DbOversight.Core.Models;
using DbOversight.Core.Ports;
using DbOversight.Core.Search;
using DbOversight.Web.Components.Pages;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using MongoDB.Bson;

namespace DbOversight.Web.Tests.Search;

public class SearchTesterPageTests : BunitContext
{
    private readonly FakeCatalog _catalog = new();
    private readonly FakeRunner _runner = new();

    public SearchTesterPageTests() => Services.AddSingleton(new SearchQueryTester(_catalog, _runner));

    private void AddIndexes()
    {
        _catalog.Indexes.Add(new("app", "items", "text", SearchIndexType.Search, SearchIndexStatus.Ready, true, """{ "mappings": { "dynamic": true } }"""));
        _catalog.Indexes.Add(new("app", "items", "vec", SearchIndexType.VectorSearch, SearchIndexStatus.Ready, true,
            """{ "fields": [ { "type": "vector", "path": "emb", "numDimensions": 3, "similarity": "cosine" } ] }"""));
    }

    private IRenderedComponent<SearchTester> RenderLoaded()
    {
        var cut = Render<SearchTester>();
        cut.WaitForAssertion(() => Assert.Empty(cut.FindAll("#st-loading")));
        return cut;
    }

    [Fact]
    public void Without_indexes_the_page_points_to_where_they_are_made() =>
        Assert.Contains("/search-indexes", RenderLoaded().Find("#st-empty").InnerHtml);

    [Fact]
    public void A_failed_listing_is_shown()
    {
        _catalog.FailList = new Exception("mongod is away");
        var cut = Render<SearchTester>();
        cut.WaitForAssertion(() => Assert.Contains("mongod is away", cut.Find("#st-load-error").TextContent));
    }

    [Fact]
    public void Searching_shows_hits_highlights_and_the_count()
    {
        AddIndexes();
        _runner.Run = new SearchRun(
            [new(new BsonDocument { { "_id", "w1" }, { "name", "<b>blue</b> widget" } }, 1.25,
                [BsonDocument.Parse("""{ "path": "name", "texts": [ { "value": "<b>", "type": "text" }, { "value": "blue", "type": "hit" } ] }""")],
                BsonDocument.Parse("""{ "value": 1.25, "description": "sum of:" }"""))],
            BsonDocument.Parse("""{ "count": { "total": 1200 } }"""), TimeSpan.FromMilliseconds(12));
        var cut = RenderLoaded();

        cut.Find("#st-text").Change("blue");
        cut.Find("#st-form").Submit();

        cut.WaitForAssertion(() => Assert.Equal("1,200 matches, first 1 shown, in 12 ms", cut.Find("#st-summary").TextContent));
        var row = cut.Find("#st-hits tbody tr");
        Assert.Contains("1.25", row.TextContent);
        Assert.Equal("blue", cut.Find("mark").TextContent);
        Assert.Contains("<b>", row.TextContent); // stored markup is text, never HTML
        Assert.Contains("sum of", cut.Find(".st-score").TextContent);
    }

    [Fact]
    public void An_empty_search_says_what_is_missing()
    {
        AddIndexes();
        var cut = RenderLoaded();
        cut.Find("#st-form").Submit();
        cut.WaitForAssertion(() => Assert.Contains("Type something", cut.Find("#st-errors").TextContent));
        Assert.Empty(_runner.Requests);
    }

    [Fact]
    public void The_address_can_name_an_index_and_the_form_follows_its_type()
    {
        AddIndexes();
        Services.GetRequiredService<NavigationManager>().NavigateTo("/search-tester?index=app.items%2Fvec");
        var cut = RenderLoaded();
        Assert.Equal("emb", cut.Find("#st-vector-path").GetAttribute("value"));
        Assert.Empty(cut.FindAll("#st-text"));

        cut.Find("#st-index").Change("app.items/text");
        Assert.NotNull(cut.Find("#st-text"));
    }

    [Fact]
    public void An_index_that_is_gone_is_reported()
    {
        AddIndexes();
        Services.GetRequiredService<NavigationManager>().NavigateTo("/search-tester?index=app.items%2Fold");
        Assert.Contains("app.items/old was not found", RenderLoaded().Find("#st-errors").TextContent);
    }

    [Fact]
    public void The_form_opens_as_json_which_can_be_changed_and_run()
    {
        AddIndexes();
        var cut = RenderLoaded();
        cut.Find("#st-text").Change("blue");
        cut.Find("#st-toggle-json").Click();
        cut.WaitForAssertion(() => Assert.Contains("\"blue\"", cut.Find("#st-json").GetAttribute("value")));

        cut.Find("#st-json").Change("""{ "exists": { "path": "name" } }""");
        cut.Find("#st-form").Submit();

        cut.WaitForAssertion(() => Assert.Equal("0 matches, in 0 ms", cut.Find("#st-summary").TextContent));
        Assert.Equal("text", _runner.Requests[0].Stage["index"]);

        cut.Find("#st-toggle-json").Click();
        cut.WaitForAssertion(() => Assert.Equal("blue", cut.Find("#st-text").GetAttribute("value")));
    }

    [Fact]
    public void The_index_cannot_be_changed_while_a_search_runs()
    {
        AddIndexes();
        _runner.Pending = new();
        var cut = RenderLoaded();
        cut.Find("#st-text").Change("blue");
        cut.Find("#st-form").Submit();
        cut.WaitForAssertion(() => Assert.True(cut.Find("#st-index").HasAttribute("disabled")));

        _runner.Pending.SetResult(_runner.Run);
        cut.WaitForAssertion(() => Assert.False(cut.Find("#st-index").HasAttribute("disabled")));
        Assert.NotNull(cut.Find("#st-summary"));
    }

    [Fact]
    public void A_failed_vector_lookup_is_shown_and_the_json_starts_from_the_index()
    {
        AddIndexes();
        var cut = RenderLoaded();
        cut.Find("#st-index").Change("app.items/vec");
        cut.Find("#st-toggle-json").Click();
        cut.WaitForAssertion(() => Assert.Contains("usable vector in 'emb'", cut.Find("#st-errors").TextContent));
        Assert.Contains("\"path\": \"emb\"", cut.Find("#st-json").GetAttribute("value"));
    }

    [Fact]
    public void An_index_shared_with_a_view_carries_a_warning()
    {
        AddIndexes();
        _catalog.Indexes[0] = _catalog.Indexes[0] with { Id = "1" };
        _catalog.Indexes.Add(_catalog.Indexes[0] with { Collection = "cheap_items" });
        Services.GetRequiredService<NavigationManager>().NavigateTo("/search-tester?index=app.items%2Ftext");
        Assert.Contains("app.cheap_items", RenderLoaded().Find("#st-view-note").TextContent);
    }

    private sealed class FakeRunner : ISearchQueryRunner
    {
        public SearchRun Run { get; set; } = new([], null, TimeSpan.Zero);
        public TaskCompletionSource<SearchRun>? Pending { get; set; }
        public List<SearchQueryRequest> Requests { get; } = [];

        public Task<SearchRun> RunAsync(SearchQueryRequest request, CancellationToken ct)
        {
            Requests.Add(request);
            return Pending?.Task ?? Task.FromResult(Run);
        }

        public Task<BsonDocument> ExplainAsync(SearchQueryRequest request, CancellationToken ct) => Task.FromResult(new BsonDocument());

        public Task<SampleVector?> FindVectorAsync(string database, string collection, string path, int? dimensions, IReadOnlyList<BsonValue> ids, CancellationToken ct) =>
            Task.FromResult<SampleVector?>(null);
    }
}
