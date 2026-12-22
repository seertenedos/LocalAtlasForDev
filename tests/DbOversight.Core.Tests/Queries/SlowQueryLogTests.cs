using DbOversight.Core.Queries;

namespace DbOversight.Core.Tests.Queries;

public class SlowQueryLogTests
{
    private static SlowQueryLog LogOf(params ProfiledOperation[] ops)
    {
        var log = new SlowQueryLog();
        foreach (var op in ops) log.Add(op);
        return log;
    }

    [Fact]
    public void Runs_of_one_shape_add_up()
    {
        var log = LogOf(
            ProfileFixtures.Find("""{"customerId":1}""", docs: 1000, keys: 5, returned: 10),
            ProfileFixtures.Find("""{"customerId":2}""", docs: 3000, keys: 7, returned: 30));

        var stats = Assert.Single(log.Snapshot().Queries);
        Assert.Equal(2, stats.Executions);
        Assert.Equal(4000, stats.DocsExamined);
        Assert.Equal(12, stats.KeysExamined);
        Assert.Equal(40, stats.Returned);
        Assert.Equal(100, stats.ExaminedPerReturned);
        Assert.Equal(6.4, stats.TotalMillis, 3);
        Assert.Equal(3.2, stats.AverageMillis, 3);
        Assert.Equal(3.2, stats.MaxMillis, 3);
    }

    [Fact]
    public void Ranking_is_by_documents_examined_per_document_returned_not_by_time()
    {
        var wasteful = ProfileFixtures.Find("""{"a":1}""", docs: 5000, returned: 1) with { Millis = 1 };
        var slowButEfficient = ProfileFixtures.Find("""{"b":1}""", plan: "IXSCAN { b: 1 }", docs: 100, keys: 100, returned: 100) with { Millis = 900 };
        var middling = ProfileFixtures.Find("""{"c":1}""", docs: 500, returned: 50) with { Millis = 50 };

        var ranked = LogOf(slowButEfficient, middling, wasteful).Snapshot().Queries;

        Assert.Equal(["""{"a":"?"}""", """{"c":"?"}""", """{"b":"?"}"""], ranked.Select(q => q.Shape.FilterShape));
    }

    [Fact]
    public void Equal_ratios_rank_by_total_documents_examined()
    {
        var small = ProfileFixtures.Find("""{"a":1}""", docs: 100, returned: 1);
        var big = ProfileFixtures.Find("""{"b":1}""", docs: 10000, returned: 100);

        var ranked = LogOf(small, big).Snapshot().Queries;

        Assert.Equal("""{"b":"?"}""", ranked[0].Shape.FilterShape);
    }

    [Fact]
    public void A_query_that_returns_nothing_is_ranked_by_what_it_examined()
    {
        var stats = Assert.Single(LogOf(ProfileFixtures.Find("""{"a":1}""", docs: 2000, returned: 0)).Snapshot().Queries);

        Assert.Equal(2000, stats.ExaminedPerReturned);
    }

    [Fact]
    public void Collection_scan_and_in_memory_sort_are_flagged()
    {
        var log = LogOf(
            ProfileFixtures.Find("""{"a":1}""", sort: """{"t":1}""", plan: "COLLSCAN", sortStage: true),
            ProfileFixtures.Find("""{"b":1}""", plan: "IXSCAN { b: 1 }", docs: 10, keys: 10));

        var byFilter = log.Snapshot().Queries.ToDictionary(q => q.Shape.FilterShape!);
        Assert.True(byFilter["""{"a":"?"}"""].CollectionScan);
        Assert.True(byFilter["""{"a":"?"}"""].InMemorySort);
        Assert.False(byFilter["""{"b":"?"}"""].CollectionScan);
        Assert.False(byFilter["""{"b":"?"}"""].InMemorySort);
        Assert.Equal(["IXSCAN { b: 1 }"], byFilter["""{"b":"?"}"""].PlanSummaries);
    }

    [Fact]
    public void GetMore_adds_its_counts_without_counting_as_another_run()
    {
        var log = LogOf(
            ProfileFixtures.Parsed("query", "\"filter\":{\"status\":\"paid\"}"),
            ProfileFixtures.Parsed("getmore", "\"status\":\"paid\""));

        var stats = Assert.Single(log.Snapshot().Queries);
        Assert.Equal(1, stats.Executions);
        Assert.Equal(667, stats.DocsExamined);
        Assert.Equal(667, stats.Returned);
    }

    [Fact]
    public void Search_queries_are_listed_apart_from_ranked_queries()
    {
        var log = LogOf(
            ProfileFixtures.Aggregate("""[{"$search":{"text":{"query":"x","path":"name"}}}]""", plan: null, docs: 0, returned: 5),
            ProfileFixtures.Find("""{"a":1}"""));

        var report = log.Snapshot();
        Assert.Single(report.Queries);
        var search = Assert.Single(report.SearchQueries);
        Assert.True(search.Shape.IsSearch);
        Assert.Empty(search.PlanSummaries);
    }

    [Theory]
    [InlineData(DbOversightApp.Name)]
    [InlineData("LocalAtlas")] // the name up to version 0.1, still in the profiler after an upgrade
    public void The_apps_own_queries_are_ignored(string app)
    {
        var log = LogOf(ProfileFixtures.Find("""{"a":1}""", app: app));

        Assert.Empty(log.Snapshot().Queries);
    }

    [Fact]
    public void The_most_wasteful_runs_are_kept_as_examples()
    {
        var log = new SlowQueryLog();
        foreach (var docs in new[] { 10, 500, 20, 900, 30 })
            log.Add(ProfileFixtures.Find("{\"a\":" + docs + "}", docs: docs));

        var stats = Assert.Single(log.Snapshot().Queries);
        Assert.Equal([900, 500, 30], stats.Examples.Select(e => e.DocsExamined));
        Assert.Contains("\"a\":900", stats.Examples[0].CommandJson);
    }

    [Fact]
    public void Summarising_queries_are_marked_because_their_ratio_is_expected_to_be_high()
    {
        var log = LogOf(
            ProfileFixtures.Aggregate("""[{"$match":{"a":1}},{"$group":{"_id":"$s","n":{"$sum":1}}}]"""),
            ProfileFixtures.Parsed("command", "\"distinct\""),
            ProfileFixtures.Find("""{"a":1}"""));

        var report = log.Snapshot().Queries;
        Assert.Equal(2, report.Count(q => q.ReturnsSummary));
        Assert.False(report.Single(q => q.Shape.Kind == QueryKind.Find).ReturnsSummary);
    }

    [Fact]
    public void First_and_last_seen_follow_the_operation_times()
    {
        var early = ProfileFixtures.Find("""{"a":1}""") with { Timestamp = new DateTimeOffset(2026, 12, 21, 1, 0, 0, TimeSpan.Zero) };
        var late = early with { Timestamp = early.Timestamp.AddHours(2) };

        var stats = Assert.Single(LogOf(late, early).Snapshot().Queries);
        Assert.Equal(early.Timestamp, stats.FirstSeen);
        Assert.Equal(late.Timestamp, stats.LastSeen);
    }

    [Fact]
    public void When_full_the_shape_seen_longest_ago_makes_room()
    {
        var log = new SlowQueryLog(maxShapes: 2);
        var t = new DateTimeOffset(2026, 12, 21, 1, 0, 0, TimeSpan.Zero);
        log.Add(ProfileFixtures.Find("""{"a":1}""") with { Timestamp = t });
        log.Add(ProfileFixtures.Find("""{"b":1}""") with { Timestamp = t.AddMinutes(1) });
        log.Add(ProfileFixtures.Find("""{"a":1}""") with { Timestamp = t.AddMinutes(2) });
        log.Add(ProfileFixtures.Find("""{"c":1}""") with { Timestamp = t.AddMinutes(3) });

        Assert.Equal(["""{"a":"?"}""", """{"c":"?"}"""], log.Snapshot().Queries.Select(q => q.Shape.FilterShape).Order());
    }

    [Fact]
    public void Internal_queries_do_not_push_out_the_applications_queries()
    {
        var log = new SlowQueryLog(maxShapes: 1);
        var t = new DateTimeOffset(2026, 12, 21, 1, 0, 0, TimeSpan.Zero);
        log.Add(ProfileFixtures.Find("""{"a":1}""") with { Timestamp = t });
        log.Add(ProfileFixtures.Find("""{"b":1}""", app: "mongodump") with { Timestamp = t.AddMinutes(1) });
        log.Add(ProfileFixtures.Find("""{"c":1}""", app: "mongodump") with { Timestamp = t.AddMinutes(2) });

        Assert.Equal("""{"a":"?"}""", Assert.Single(log.Snapshot().Queries).Shape.FilterShape);
        Assert.Equal(2, log.Snapshot(includeInternal: true).Queries.Count);
    }

    [Fact]
    public void Clear_forgets_everything()
    {
        var log = LogOf(ProfileFixtures.Find("""{"a":1}"""));
        log.Clear();
        Assert.Empty(log.Snapshot().Queries);
    }

    [Theory]
    [InlineData("mongot steady state sync")]
    [InlineData("mongot")]
    [InlineData("mongodump")]
    [InlineData("mongorestore")]
    public void Traffic_from_the_stacks_own_helpers_is_left_out_unless_asked_for(string app)
    {
        var log = LogOf(ProfileFixtures.Find("{}", app: app));

        Assert.Empty(log.Snapshot().Queries);
        Assert.True(Assert.Single(log.Snapshot(includeInternal: true).Queries).IsInternal);
    }

    [Fact]
    public void An_application_whose_name_only_starts_like_a_helper_is_kept()
    {
        Assert.False(Assert.Single(LogOf(ProfileFixtures.Find("{}", app: "mongotastic-shop")).Snapshot().Queries).IsInternal);
    }

    [Fact]
    public void A_backup_reading_a_collection_does_not_add_to_the_applications_own_query()
    {
        var log = LogOf(ProfileFixtures.Find("{}", docs: 10), ProfileFixtures.Find("{}", docs: 5000, app: "mongodump"));

        Assert.Equal(10, Assert.Single(log.Snapshot().Queries).DocsExamined);
        Assert.Equal(2, log.Snapshot(includeInternal: true).Queries.Count);
    }
}
