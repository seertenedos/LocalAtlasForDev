using DbOversight.Core.Ports;
using DbOversight.Core.QueryCheck;
using DbOversight.Core.Setup;
using Microsoft.Extensions.Time.Testing;

namespace DbOversight.Core.Tests.QueryCheck;

public class QueryCheckSessionTests
{
    private static readonly CancellationToken Ct = CancellationToken.None;
    private readonly FakeMongoAdmin _admin = new();
    private readonly FakeTimeProvider _time = new();
    private readonly QueryCheckSession _check;

    public QueryCheckSessionTests()
    {
        _admin.Collections["shop"] = [];
        _check = new QueryCheckSession(_admin, new SetupOptions(), _time);
    }

    /// <summary>One entry, stamped with the server's clock plus an offset.</summary>
    private void Query(string filter = """{"customerId":7}""", string plan = "COLLSCAN", int atMs = 0, string db = "shop",
        string collection = "orders", string app = "shop-tests", long docs = 500, string? op = null)
    {
        var command = op is null ? $$"""{"find":"{{collection}}","filter":{{filter}}}""" : $$"""{"mapReduce":"{{collection}}"}""";
        _admin.AddProfile(db, $$"""
            {"op":"{{op ?? "query"}}","ns":"{{db}}.{{collection}}","command":{{command}},"docsExamined":{{docs}},"nreturned":2,"planSummary":"{{plan}}",
             "appName":"{{app}}","ts":{"$date":"{{_admin.Now.AddMilliseconds(atMs):yyyy-MM-ddTHH:mm:ss.fffZ}}"} }
            """);
    }

    private const string Indexed = "IXSCAN { customerId: 1 }";
    private async Task<QueryCheckReport> Finish(string[]? allow = null, bool allowGaps = false) =>
        (await _check.FinishAsync(allow ?? [], allowGaps, Ct))!;

    [Fact]
    public async Task Indexed_queries_pass()
    {
        await _check.StartAsync(["shop"], Ct);
        Query(plan: Indexed);
        var report = await Finish();
        Assert.Equal(QueryCheckVerdict.Passed, report.Verdict);
        Assert.Equal(1, report.QueriesChecked);
        Assert.StartsWith("Query check: PASSED", report.ToText());
        Assert.Contains("1 query checked in shop.", report.ToText());
    }

    [Fact]
    public async Task A_scan_fails_with_the_query_and_a_suggested_index()
    {
        await _check.StartAsync(["shop"], Ct);
        Query("""{"customerId":7}""", docs: 100);
        Query("""{"customerId":8}""", docs: 500);
        var report = await Finish();

        Assert.Equal(QueryCheckVerdict.Failed, report.Verdict);
        var scan = Assert.Single(report.Scans);
        Assert.Equal((2, 500, "{ customerId: 1 }"), (scan.Runs, scan.DocsExamined, scan.SuggestedIndex));
        var text = report.ToText();
        Assert.Contains("""shop.orders  find {"customerId":"?"}""", text);
        Assert.Contains("2 runs, reading up to 500 documents to return 2. App: shop-tests.", text);
        Assert.Contains("Try an index on { customerId: 1 }", text);
    }

    [Fact]
    public async Task Queries_from_before_the_start_do_not_count()
    {
        Query(atMs: -5000);
        await _check.StartAsync(["shop"], Ct);
        Query(plan: Indexed);
        Assert.Equal(QueryCheckVerdict.Passed, (await Finish()).Verdict);
    }

    [Fact]
    public async Task Scans_seen_by_earlier_polls_are_kept_and_counted_once()
    {
        await _check.StartAsync(["shop"], Ct);
        Query(atMs: 100);
        await _check.PollAsync(Ct);
        await _check.PollAsync(Ct);
        // Recorded late, with an earlier time than one already read.
        Query("""{"region":"x"}""", atMs: 50);
        var report = await Finish();
        Assert.Equal(2, report.Scans.Count);
        Assert.All(report.Scans, s => Assert.Equal(1, s.Runs));
    }

    [Fact]
    public async Task Allowed_collections_and_whole_reads_are_listed_but_pass()
    {
        await _check.StartAsync(["shop"], Ct);
        Query(collection: "countries");
        Query("{}");
        var report = await Finish(allow: ["shop.countries"]);
        Assert.Equal(QueryCheckVerdict.Passed, report.Verdict);
        Assert.Equal("shop.countries", Assert.Single(report.Allowed).Namespace);
        Assert.Equal("shop.orders", Assert.Single(report.WholeCollectionReads).Namespace);
        Assert.Contains("Allowed collection scans", report.ToText());
        Assert.Contains("these do not fail the check", report.ToText());
    }

    [Theory]
    [InlineData("DbOversight")]
    [InlineData("LocalAtlas")] // the name up to version 0.1
    [InlineData("mongodump")]
    [InlineData("mongot steady state sync")]
    public async Task The_stacks_own_queries_do_not_count(string app)
    {
        await _check.StartAsync(["shop"], Ct);
        Query(app: app);
        Assert.Equal(QueryCheckVerdict.Incomplete, (await Finish()).Verdict); // nothing of the application's was seen
    }

    [Fact]
    public async Task A_dropped_database_is_not_a_pass_and_recording_resumes()
    {
        await _check.StartAsync(["shop"], Ct);
        Query(plan: Indexed);
        _admin.LoseProfile("shop");
        await _check.PollAsync(Ct);
        Assert.Equal(2, _admin.ProfilingLevels["shop"]);
        Query(plan: Indexed);

        var report = await Finish();
        Assert.Equal(QueryCheckVerdict.Incomplete, report.Verdict);
        Assert.Contains("the database was dropped", Assert.Single(report.Gaps));
        Assert.Contains("Some queries may have been missed", report.ToText());
    }

    [Fact]
    public async Task A_wrapped_buffer_is_not_a_pass_unless_gaps_are_allowed()
    {
        await _check.StartAsync(["shop"], Ct);
        _admin.LoseProfile("shop", levelAfter: 2);
        Query(plan: Indexed);
        var report = await Finish(allowGaps: true);
        Assert.Contains("DB_OVERSIGHT_PROFILE_SIZE_MB", Assert.Single(report.Gaps));
        Assert.Equal(QueryCheckVerdict.Passed, report.Verdict);
    }

    [Fact]
    public async Task A_scan_outranks_a_gap()
    {
        await _check.StartAsync(["shop"], Ct);
        _admin.LoseProfile("shop", levelAfter: 2);
        Query();
        Assert.Equal(QueryCheckVerdict.Failed, (await Finish()).Verdict);
    }

    [Fact]
    public async Task Seeing_no_queries_never_passes()
    {
        await _check.StartAsync(["shop"], Ct);
        var report = await Finish(allowGaps: true);
        Assert.Equal(QueryCheckVerdict.Incomplete, report.Verdict);
        Assert.Contains("shop: no queries were recorded", Assert.Single(report.Gaps));

        await _check.StartAsync([], Ct);
        Assert.Contains("No queries were recorded", Assert.Single((await Finish()).Gaps));
    }

    [Fact]
    public async Task Without_names_a_new_database_is_recorded_but_leaves_a_gap()
    {
        Assert.Equal(["shop"], await _check.StartAsync([], Ct));
        _admin.ProfilingLevels["crm"] = 0;
        _admin.Collections["crm"] = [];
        await _check.PollAsync(Ct);
        Query(db: "crm");
        var report = await Finish();
        Assert.Equal(["crm", "shop"], report.Databases);
        Assert.Contains("crm: created after the check started", Assert.Single(report.Gaps));
        Assert.Equal("crm.orders", Assert.Single(report.Scans).Namespace);
    }

    [Fact]
    public async Task With_names_other_databases_are_left_alone_and_new_ones_are_mentioned()
    {
        _admin.Collections["old"] = [];
        await _check.StartAsync(["shop"], Ct);
        Query(plan: Indexed);
        _admin.Collections["crm"] = [];
        var report = await Finish();
        Assert.Equal(QueryCheckVerdict.Passed, report.Verdict);
        Assert.Equal(["crm"], report.NotChecked);
        Assert.Contains("New databases that were not checked: crm", report.ToText());
    }

    [Fact]
    public async Task An_operation_the_app_cannot_read_fails_when_it_scans()
    {
        await _check.StartAsync(["shop"], Ct);
        Query(op: "command");
        var report = await Finish(allowGaps: true);
        Assert.Equal(QueryCheckVerdict.Failed, report.Verdict);
        Assert.Contains("cannot read this kind of operation", Assert.Single(report.Scans).Note);
    }

    [Theory]
    // The form MongoDB 9.0.9 gives commands that are too large to keep.
    [InlineData("update", "{ q: { k: { $in: [ 0, 1, 2", "COLLSCAN", 500, 0, true)]
    [InlineData("query", "{ find: \\\"orders\\\", filter: { k", "COLLSCAN", 500, 0, true)]
    [InlineData("query", "{ find: \\\"orders\\\", filter: { k", "IXSCAN { k: 1 }", 500, 500, false)]
    [InlineData("command", "{ aggregate: \\\"orders\\\", pipeline: [", "IXSCAN { k: 1 }", 500, 9, true)]
    [InlineData("command", "{ aggregate: \\\"orders\\\", pipeline: [", "IXSCAN { k: 1 }", 9, 9, false)]
    public async Task A_command_too_large_for_the_profiler_is_judged_by_its_plan(string op, string text, string plan, long docs, long keys, bool fails)
    {
        await _check.StartAsync(["shop"], Ct);
        _admin.AddProfile("shop", $$"""
            {"op":"{{op}}","ns":"shop.orders","command":{"$truncated":"{{text}}"},"docsExamined":{{docs}},"keysExamined":{{keys}},"planSummary":"{{plan}}",
             "ts":{"$date":"{{_admin.Now:yyyy-MM-ddTHH:mm:ss.fffZ}}"} }
            """);
        var report = await Finish();
        Assert.Equal(fails ? QueryCheckVerdict.Failed : QueryCheckVerdict.Passed, report.Verdict);
        Assert.Equal(1, report.QueriesChecked);
        if (fails) Assert.Contains("too large for the profiler", report.ToText());
    }

    [Theory]
    [InlineData("""[{"$match":{"k":7}}]""", "{}", QueryCheckVerdict.Failed)]
    [InlineData("""[{"$project":{"k":1}}]""", "{}", QueryCheckVerdict.Passed)]
    [InlineData("""[{"$project":{"k":1}}]""", """{"k":7}""", QueryCheckVerdict.Failed)]
    public async Task The_stages_of_a_view_count(string pipeline, string filter, QueryCheckVerdict expected)
    {
        _admin.Views.Add(new ViewDefinition("inner", "orders", pipeline));
        _admin.Views.Add(new ViewDefinition("outer", "inner", "[]"));
        await _check.StartAsync(["shop"], Ct);
        Query(filter, collection: "outer");
        var report = await Finish();
        Assert.Equal(expected, report.Verdict);
        if (expected != QueryCheckVerdict.Failed) return;
        Assert.Contains("outer is a view", report.ToText());
        Assert.Null(Assert.Single(report.Scans).SuggestedIndex);
    }

    [Fact]
    public async Task Profiling_turned_off_just_before_the_finish_is_not_a_pass()
    {
        await _check.StartAsync(["shop"], Ct);
        Query(plan: Indexed);
        _admin.ProfilingLevels["shop"] = 0; // the old marker is still there
        var report = await Finish();
        Assert.Equal(QueryCheckVerdict.Incomplete, report.Verdict);
        Assert.Contains("recording stopped", Assert.Single(report.Gaps));
    }

    [Fact]
    public async Task A_short_outage_is_ridden_out_but_one_at_the_end_is_not_a_pass()
    {
        await _check.StartAsync(["shop"], Ct);
        Query(plan: Indexed);
        _admin.Failure = new MongoAdminException(MongoAdminFailure.Unreachable, "down");
        await _check.PollAsync(Ct);
        _admin.Failure = null;
        Assert.Equal(QueryCheckVerdict.Passed, (await Finish()).Verdict);

        await _check.StartAsync(["shop"], Ct);
        _admin.Failure = new MongoAdminException(MongoAdminFailure.Unreachable, "down");
        var report = await Finish();
        Assert.Equal(QueryCheckVerdict.Incomplete, report.Verdict);
        Assert.Contains(report.Gaps, g => g.Contains("could not be read at the end: down"));
    }

    [Fact]
    public async Task Finish_without_a_running_check_returns_nothing()
    {
        Assert.Null(await _check.FinishAsync([], false, Ct));
        await _check.StartAsync(["shop"], Ct);
        await Finish();
        Assert.Null(await _check.FinishAsync([], false, Ct));

        await _check.StartAsync(["shop"], Ct);
        _time.Advance(QueryCheckSession.MaxDuration + TimeSpan.FromMinutes(1));
        await _check.PollAsync(Ct);
        Assert.Null(await _check.FinishAsync([], false, Ct));
    }
}
