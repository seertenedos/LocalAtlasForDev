using Bunit;
using DbOversight.Core.Metrics;
using DbOversight.Core.Models;
using DbOversight.Core.Search;
using DbOversight.Web.Components.Pages;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;

namespace DbOversight.Web.Tests.Search;

public class SearchIndexesPageTests : BunitContext
{
    private readonly FakeCatalog _catalog = new();
    private readonly FakeMongot _mongot = new();
    private readonly FakeDisk _disk = new();
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 21, 5, 0, 0, TimeSpan.Zero));

    public SearchIndexesPageTests()
    {
        Services.AddSingleton<TimeProvider>(_time);
        Services.AddSingleton(new SearchIndexManager(_catalog, _mongot, _disk, _time));
    }

    private static SearchIndexInfo Index(string name, SearchIndexStatus status, bool queryable = true, string? message = null,
        SearchIndexType type = SearchIndexType.Search) =>
        new("app", "items", name, type, status, queryable, """{ "mappings": { "dynamic": true } }""", "id-" + name, message);

    private IRenderedComponent<SearchIndexes> RenderLoaded()
    {
        var cut = Render<SearchIndexes>();
        cut.WaitForAssertion(() => Assert.Empty(cut.FindAll("#si-loading")));
        return cut;
    }

    [Fact]
    public void Shows_an_empty_state_when_there_are_no_indexes()
    {
        var cut = RenderLoaded();
        Assert.NotNull(cut.Find("#si-empty"));
    }

    [Fact]
    public void Lists_indexes_with_status_type_and_mongot_metrics()
    {
        _catalog.Indexes.Add(Index("default", SearchIndexStatus.Ready));
        _catalog.Indexes.Add(Index("vec", SearchIndexStatus.Failed, false, "bad field", SearchIndexType.VectorSearch));
        _mongot.Metrics = PrometheusTextParser.Parse("""
            mongot_index_stats_numLuceneDocs{generationId_logString="g-u0-a",indexId_logString="id-default"} 500
            mongot_index_stats_indexSizeBytes{generationId_logString="g-u0-a",indexId_logString="id-default"} 53938
            """);

        var cut = RenderLoaded();

        var ready = cut.Find("tr[data-index='app.items/default']");
        Assert.Contains("READY", ready.TextContent);
        Assert.Contains("500", ready.TextContent);
        Assert.Contains("52.7 KB", ready.TextContent);
        var failed = cut.Find("tr[data-index='app.items/vec']");
        Assert.Contains("FAILED", failed.TextContent);
        Assert.Contains("bad field", failed.TextContent);
        Assert.Contains("Vector search", failed.TextContent);
    }

    [Fact]
    public void Pending_index_shows_the_disk_warning_when_the_disk_is_nearly_full()
    {
        _catalog.Indexes.Add(Index("default", SearchIndexStatus.Pending, false));
        _disk.Usage = new DiskUsage(1000, 100);

        var cut = RenderLoaded();

        Assert.Contains("85%", cut.Find("tr[data-index='app.items/default'] .si-disk-warn").TextContent);
        Assert.Contains("85%", cut.Find("#si-banner").TextContent);
    }

    [Fact]
    public void Creating_an_index_validates_live_and_calls_the_server()
    {
        _catalog.Collections.Add(new MongoNamespace("app", "items"));
        var cut = RenderLoaded();

        cut.Find("#si-new").Click();
        cut.Find("#si-db").Input("app");
        cut.Find("#si-coll").Input("items");
        cut.Find("#si-json").Input("{");
        Assert.NotEmpty(cut.FindAll("#si-errors li"));
        Assert.True(cut.Find("#si-save").HasAttribute("disabled"));

        cut.Find("#si-template").Change("vector");
        Assert.Empty(cut.FindAll("#si-errors"));
        Assert.Equal("vector_index", cut.Find("#si-name").GetAttribute("value"));
        cut.Find("#si-save").Click();

        Assert.Equal("create app.items vector_index VectorSearch", Assert.Single(_catalog.Calls));
        Assert.Empty(cut.FindAll("#si-editor"));
        Assert.Contains("PENDING", cut.Find("#si-message").TextContent);
        cut.WaitForAssertion(() => Assert.NotNull(cut.Find("tr[data-index='app.items/vector_index']")));
    }

    [Fact]
    public void Server_errors_stay_in_the_editor()
    {
        _catalog.FailWrites = new InvalidOperationException("Duplicate index name: default");
        var cut = RenderLoaded();

        cut.Find("#si-new").Click();
        cut.Find("#si-db").Input("app");
        cut.Find("#si-coll").Input("items");
        cut.Find("#si-save").Click();

        Assert.Contains("Duplicate index name", cut.Find("#si-save-errors").TextContent);
        Assert.NotNull(cut.Find("#si-editor"));
    }

    [Fact]
    public void Cancel_closes_the_editor_without_saving()
    {
        var cut = RenderLoaded();
        cut.Find("#si-new").Click();
        cut.Find("#si-cancel").Click();
        Assert.Empty(cut.FindAll("#si-editor"));
        Assert.Empty(_catalog.Calls);
    }

    [Fact]
    public void Editing_locks_identity_and_updates_the_definition()
    {
        _catalog.Indexes.Add(Index("default", SearchIndexStatus.Ready));
        var cut = RenderLoaded();

        cut.Find("tr[data-index='app.items/default'] [data-action='edit']").Click();
        Assert.True(cut.Find("#si-name").HasAttribute("disabled"));
        Assert.True(cut.Find("#si-db").HasAttribute("disabled"));
        Assert.Empty(cut.FindAll("#si-template"));

        const string json = """{ "mappings": { "dynamic": false, "fields": { "title": { "type": "string" } } } }""";
        cut.Find("#si-json").Input(json);
        cut.Find("#si-save").Click();

        Assert.Equal($"update app.items default {json}", Assert.Single(_catalog.Calls));
        Assert.Contains("rebuilding", cut.Find("#si-message").TextContent);
    }

    [Fact]
    public void Delete_asks_for_confirmation_inline_first()
    {
        _catalog.Indexes.Add(Index("default", SearchIndexStatus.Ready));
        var cut = RenderLoaded();
        const string row = "tr[data-index='app.items/default']";

        cut.Find($"{row} [data-action='delete']").Click();
        cut.Find($"{row} [data-action='cancel-delete']").Click();
        Assert.Empty(_catalog.Calls);

        cut.Find($"{row} [data-action='delete']").Click();
        cut.Find($"{row} [data-action='confirm-delete']").Click();
        Assert.Equal("drop app.items default", Assert.Single(_catalog.Calls));
        Assert.Contains("Deleting", cut.Find("#si-message").TextContent);
    }

    [Fact]
    public void Failed_delete_is_reported()
    {
        _catalog.Indexes.Add(Index("default", SearchIndexStatus.Ready));
        var cut = RenderLoaded();
        _catalog.FailWrites = new InvalidOperationException("index not found");
        cut.Find("tr [data-action='delete']").Click();
        cut.Find("tr [data-action='confirm-delete']").Click();
        Assert.Contains("index not found", cut.Find("#si-message").TextContent);
        Assert.Contains("si-alert-bad", cut.Find("#si-message").ClassName);

        // The page reloads in the background after a delete, so each click may take effect a moment later.
        _catalog.FailWrites = null;
        cut.Find("tr [data-action='delete']").Click();
        cut.WaitForElement("tr [data-action='confirm-delete']").Click();
        cut.WaitForAssertion(() => Assert.Contains("si-alert-ok", cut.Find("#si-message").ClassName));
    }

    [Fact]
    public void Polls_quickly_while_an_index_builds_and_picks_up_the_new_status()
    {
        _catalog.Indexes.Add(Index("default", SearchIndexStatus.Building, false));
        var cut = RenderLoaded();
        Assert.Contains("BUILDING", cut.Find("tr[data-index='app.items/default']").TextContent);

        _catalog.Indexes[0] = Index("default", SearchIndexStatus.Ready);
        _time.Advance(SearchIndexRefreshPolicy.Fast);

        cut.WaitForAssertion(() => Assert.Contains("READY", cut.Find("tr[data-index='app.items/default']").TextContent));
    }

    [Fact]
    public void Settled_page_does_not_reload_before_the_slow_interval()
    {
        _catalog.Indexes.Add(Index("default", SearchIndexStatus.Ready));
        var cut = RenderLoaded();
        var loads = _catalog.ListCount;

        _time.Advance(SearchIndexRefreshPolicy.Fast);
        Assert.Equal(loads, _catalog.ListCount);

        _time.Advance(SearchIndexRefreshPolicy.Slow);
        cut.WaitForAssertion(() => Assert.True(_catalog.ListCount > loads));
    }

    [Fact]
    public void Refresh_button_reloads_immediately()
    {
        var cut = RenderLoaded();
        var loads = _catalog.ListCount;
        cut.Find("#si-refresh").Click();
        cut.WaitForAssertion(() => Assert.True(_catalog.ListCount > loads));
    }

    [Fact]
    public void A_failed_listing_is_not_shown_as_an_empty_collection()
    {
        _catalog.FailList = new InvalidOperationException("mongod down");
        var cut = RenderLoaded();
        Assert.Contains("mongod down", cut.Find("#si-problems").TextContent);
        Assert.Empty(cut.FindAll("#si-empty"));
    }

    [Fact]
    public void Mongot_problems_are_shown_without_hiding_the_list()
    {
        _catalog.Indexes.Add(Index("default", SearchIndexStatus.Ready));
        _mongot.Readiness = MongotReadiness.Unreachable;
        var cut = RenderLoaded();
        Assert.Contains("unreachable", cut.Find("#si-banner").TextContent);
        Assert.NotNull(cut.Find("tr[data-index='app.items/default']"));
    }
}
