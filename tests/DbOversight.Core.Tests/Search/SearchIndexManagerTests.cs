using DbOversight.Core.Metrics;
using DbOversight.Core.Models;
using DbOversight.Core.Ports;
using DbOversight.Core.Search;
using Microsoft.Extensions.Time.Testing;

namespace DbOversight.Core.Tests.Search;

public class SearchIndexManagerTests
{
    private const string Dynamic = """{ "mappings": { "dynamic": true } }""";

    private readonly FakeCatalog _catalog = new();
    private readonly FakeMongot _mongot = new();
    private readonly FakeDisk _disk = new();
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 21, 5, 0, 0, TimeSpan.Zero));

    private SearchIndexManager Manager() => new(_catalog, _mongot, _disk, _time);

    [Fact]
    public async Task Load_joins_indexes_metrics_disk_and_readiness()
    {
        _catalog.Indexes.Add(new("app", "items", "default", SearchIndexType.Search, SearchIndexStatus.Pending, false, Dynamic, "id1"));
        _mongot.Metrics = PrometheusTextParser.Parse(
            """mongot_index_stats_numLuceneDocs{generationId_logString="id1-f6-u0-a0",indexId_logString="id1"} 42""");
        _disk.Usage = new DiskUsage(100, 10);

        var o = await Manager().LoadAsync(CancellationToken.None);

        var row = Assert.Single(o.Rows);
        Assert.Equal(42, row.Metrics!.Documents);
        Assert.NotNull(row.DiskWarning);
        Assert.Equal(DiskStatus.Critical, o.Disk!.Status);
        Assert.Equal(_time.GetUtcNow(), o.LoadedAt);
        Assert.Empty(o.Problems);
    }

    [Fact]
    public async Task Load_survives_each_source_failing_and_reports_why()
    {
        _catalog.Throw = new InvalidOperationException("mongod down");
        _mongot.ThrowOnMetrics = true;
        _disk.Throw = true;

        var o = await Manager().LoadAsync(CancellationToken.None);

        Assert.Empty(o.Rows);
        Assert.Null(o.Disk);
        Assert.Contains(o.Problems, p => p.Contains("mongod down"));
        Assert.Contains(o.Problems, p => p.Contains("metrics", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(o.Problems, p => p.Contains("disk", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task Load_keeps_indexes_from_namespaces_that_listed_and_reports_the_rest()
    {
        _catalog.Indexes.Add(new("app", "items", "default", SearchIndexType.Search, SearchIndexStatus.Ready, true, Dynamic, "id1"));
        _catalog.Failures.Add("app.broken: Unauthorized");
        var o = await Manager().LoadAsync(CancellationToken.None);
        Assert.Single(o.Rows);
        Assert.Equal(["app.broken: Unauthorized"], o.Problems);
    }

    [Fact]
    public async Task Load_with_unreadable_disk_has_no_assessment_and_no_problem()
    {
        _disk.Usage = null;
        var o = await Manager().LoadAsync(CancellationToken.None);
        Assert.Null(o.Disk);
        Assert.Empty(o.Problems);
    }

    [Fact]
    public async Task Load_skips_metrics_when_mongot_is_unreachable()
    {
        _mongot.Readiness = MongotReadiness.Unreachable;
        _mongot.ThrowOnMetrics = true;
        var o = await Manager().LoadAsync(CancellationToken.None);
        Assert.Equal(MongotReadiness.Unreachable, o.Readiness);
        Assert.Empty(o.Problems);
    }

    [Fact]
    public async Task Load_passes_cancellation_through()
    {
        _catalog.Throw = new OperationCanceledException();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Manager().LoadAsync(CancellationToken.None));
    }

    [Fact]
    public async Task Create_validates_before_calling_the_server()
    {
        var r = await Manager().CreateAsync(new SearchIndexDraft("app", "items", "", SearchIndexType.Search, "{"), CancellationToken.None);
        Assert.False(r.Succeeded);
        Assert.NotEmpty(r.Errors);
        Assert.Empty(_catalog.Calls);
    }

    [Fact]
    public async Task Create_sends_the_spec_and_returns_warnings()
    {
        var json = """{ "mappings": { "dynamic": true }, "mapings": 1 }""";
        var r = await Manager().CreateAsync(new SearchIndexDraft(" app ", " items ", "default", SearchIndexType.Search, json), CancellationToken.None);
        Assert.True(r.Succeeded, string.Join(";", r.Errors));
        Assert.NotEmpty(r.Warnings);
        Assert.Equal("create app.items default Search", Assert.Single(_catalog.Calls));
    }

    [Fact]
    public async Task Server_errors_come_back_as_messages()
    {
        _catalog.Throw = new InvalidOperationException("Duplicate index name");
        var r = await Manager().CreateAsync(new SearchIndexDraft("app", "items", "default", SearchIndexType.Search, Dynamic), CancellationToken.None);
        Assert.False(r.Succeeded);
        Assert.Contains("Duplicate index name", r.Errors.Single());
    }

    [Fact]
    public async Task Update_validates_then_updates()
    {
        var bad = await Manager().UpdateAsync(new SearchIndexDraft("app", "items", "default", SearchIndexType.Search, "{}"), CancellationToken.None);
        Assert.False(bad.Succeeded);
        var ok = await Manager().UpdateAsync(new SearchIndexDraft("app", "items", "default", SearchIndexType.Search, Dynamic), CancellationToken.None);
        Assert.True(ok.Succeeded);
        Assert.Equal("update app.items default Search", Assert.Single(_catalog.Calls));
    }

    [Fact]
    public async Task Update_reports_server_errors()
    {
        _catalog.Throw = new InvalidOperationException("no such index");
        var r = await Manager().UpdateAsync(new SearchIndexDraft("app", "items", "default", SearchIndexType.Search, Dynamic), CancellationToken.None);
        Assert.Contains("no such index", r.Errors.Single());
    }

    [Fact]
    public async Task Drop_calls_the_server_and_reports_errors()
    {
        Assert.True((await Manager().DropAsync("app", "items", "default", CancellationToken.None)).Succeeded);
        Assert.Equal("drop app.items default", Assert.Single(_catalog.Calls));

        _catalog.Throw = new InvalidOperationException("gone");
        var r = await Manager().DropAsync("app", "items", "default", CancellationToken.None);
        Assert.False(r.Succeeded);
        Assert.Contains("gone", r.Errors.Single());
    }

    [Fact]
    public async Task Collections_are_listed_and_failures_give_an_empty_list()
    {
        _catalog.Collections.Add(new MongoNamespace("app", "items"));
        Assert.Single(await Manager().ListCollectionsAsync(CancellationToken.None));
        _catalog.Throw = new InvalidOperationException("x");
        Assert.Empty(await Manager().ListCollectionsAsync(CancellationToken.None));
    }

    [Fact]
    public void Templates_are_exposed_for_the_editor() =>
        Assert.Same(SearchIndexTemplates.All, SearchIndexManager.Templates);

    private sealed class FakeCatalog : ISearchIndexCatalog
    {
        public List<SearchIndexInfo> Indexes { get; } = [];
        public List<MongoNamespace> Collections { get; } = [];
        public List<string> Calls { get; } = [];
        public Exception? Throw { get; set; }

        private void Maybe() { if (Throw is not null) throw Throw; }

        public Task<IReadOnlyList<SearchIndexInfo>> ListAsync(string database, string collection, CancellationToken ct)
        { Maybe(); return Task.FromResult<IReadOnlyList<SearchIndexInfo>>(Indexes.Where(i => i.Database == database && i.Collection == collection).ToList()); }
        public List<string> Failures { get; } = [];
        public Task<SearchIndexListing> ListAllAsync(CancellationToken ct) { Maybe(); return Task.FromResult(new SearchIndexListing(Indexes, Failures)); }
        public Task<IReadOnlyList<MongoNamespace>> ListCollectionsAsync(CancellationToken ct) { Maybe(); return Task.FromResult<IReadOnlyList<MongoNamespace>>(Collections); }
        public Task CreateAsync(string database, string collection, SearchIndexSpec spec, CancellationToken ct)
        { Maybe(); Calls.Add($"create {database}.{collection} {spec.Name} {spec.Type}"); return Task.CompletedTask; }
        public Task UpdateAsync(string database, string collection, SearchIndexSpec spec, CancellationToken ct)
        { Maybe(); Calls.Add($"update {database}.{collection} {spec.Name} {spec.Type}"); return Task.CompletedTask; }
        public Task DropAsync(string database, string collection, string name, CancellationToken ct)
        { Maybe(); Calls.Add($"drop {database}.{collection} {name}"); return Task.CompletedTask; }
    }

    private sealed class FakeMongot : IMongotClient
    {
        public MongotReadiness Readiness { get; set; } = MongotReadiness.Ready;
        public IReadOnlyList<MetricSample> Metrics { get; set; } = [];
        public bool ThrowOnMetrics { get; set; }
        public Task<MongotReadiness> GetReadinessAsync(CancellationToken ct) => Task.FromResult(Readiness);
        public Task<IReadOnlyList<MetricSample>> GetMetricsAsync(CancellationToken ct) =>
            ThrowOnMetrics ? throw new HttpRequestException("refused") : Task.FromResult(Metrics);
    }

    private sealed class FakeDisk : IDiskSpaceProbe
    {
        public DiskUsage? Usage { get; set; } = new DiskUsage(100, 60);
        public bool Throw { get; set; }
        public Task<DiskUsage?> ReadAsync(CancellationToken ct) => Throw ? throw new IOException("dbStats failed") : Task.FromResult(Usage);
    }
}
