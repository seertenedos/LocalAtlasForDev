using DbOversight.Core.Indexes;
using DbOversight.Core.Queries;
using DbOversight.Core.Tests.Queries;

namespace DbOversight.Core.Tests.Indexes;

public class IndexAdviceReportTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 21, 12, 0, 0, TimeSpan.Zero);

    private static IndexAdviceReport Build(IEnumerable<ProfiledOperation> ops, params IndexInfo[] ordersIndexes)
    {
        var log = new SlowQueryLog();
        foreach (var op in ops) log.Add(op);
        return IndexAdviceReport.Build(log.Snapshot(), [new CollectionIndexes("shop", "orders", [Ix.Id, .. ordersIndexes])], Now);
    }

    [Fact]
    public void A_collection_scan_gets_a_suggestion_with_the_query_it_came_from_and_a_command_to_create_it()
    {
        var report = Build([ProfileFixtures.Find("""{"customerId":7}""", sort: """{"createdAt":-1}""", sortStage: true)]);

        var suggestion = Assert.Single(report.Suggestions);
        Assert.Equal("shop", suggestion.Database);
        Assert.Equal("orders", suggestion.Collection);
        Assert.Equal("customerId:1, createdAt:-1", Ix.Text(suggestion.Keys));
        Assert.Equal("customerId_1_createdAt_-1", suggestion.Name);
        Assert.Equal("""db.getSiblingDB("shop").getCollection("orders").createIndex({ "customerId": 1, "createdAt": -1 })""", suggestion.CreateCommand);
        Assert.Equal("""{"customerId":"?"}""", Assert.Single(suggestion.Queries).Shape.FilterShape);
    }

    [Fact]
    public void A_suggestion_gets_a_free_name_when_a_special_index_on_the_same_fields_has_the_usual_one()
    {
        var suggestion = Assert.Single(Build([ProfileFixtures.Find("""{"a":1}""")],
            Ix.Index("a_1", "a") with { Sparse = true }, Ix.Index("a_1_2", "a") with { Partial = true }).Suggestions);

        Assert.Equal("a_1_3", suggestion.Name);
        Assert.EndsWith(""".createIndex({ "a": 1 }, { name: "a_1_3" })""", suggestion.CreateCommand);
    }

    [Fact]
    public void Hidden_indexes_are_listed_with_the_queries_that_need_them_first()
    {
        var report = Build([ProfileFixtures.Find("""{"b":1}""")],
            Ix.Index("a_1", "a") with { Hidden = true, Unique = true, Ops = 0 },
            Ix.Index("b_1", "b") with { Hidden = true, Ops = 0 });

        Assert.Equal(["b_1", "a_1"], report.Hidden.Select(h => h.Index.Name));
        Assert.Equal("""{"b":"?"}""", Assert.Single(report.Hidden[0].NeededBy).Shape.FilterShape);
        Assert.Equal("""db.getSiblingDB("shop").getCollection("orders").dropIndex("b_1")""", report.Hidden[0].DropCommand);
        Assert.Null(report.Hidden[0].Caution);
        Assert.Empty(report.Hidden[1].NeededBy);
        Assert.Contains("unique", report.Hidden[1].Caution);
        Assert.Empty(report.Suggestions);
        Assert.Empty(report.Unused);
    }

    [Fact]
    public void Shapes_that_need_the_same_index_share_one_suggestion()
    {
        var report = Build([
            ProfileFixtures.Find("""{"customerId":7}"""),
            ProfileFixtures.Parsed("update", "\"customerId\":12"),
            ProfileFixtures.Find("""{"status":"x"}"""),
        ]);

        Assert.Equal(2, report.Suggestions.Count);
        Assert.Equal(2, report.Suggestions.Single(s => s.Keys[0].Field == "customerId").Queries.Count);
    }

    [Fact]
    public void Suggestions_are_ordered_by_how_many_documents_their_queries_examined()
    {
        var report = Build([
            ProfileFixtures.Find("""{"a":1}""", docs: 100),
            ProfileFixtures.Find("""{"b":1}""", docs: 9000),
        ]);

        Assert.Equal(["b", "a"], report.Suggestions.Select(s => s.Keys[0].Field));
    }

    [Fact]
    public void Efficient_queries_get_no_advice()
    {
        var report = Build([ProfileFixtures.Find("""{"zip":1}""", plan: "IXSCAN { zip: 1 }", docs: 10, keys: 10, returned: 10)]);

        Assert.Empty(report.Suggestions);
        Assert.Empty(report.Declined);
    }

    [Fact]
    public void An_index_scan_that_reads_far_more_than_it_returns_gets_advice()
    {
        var report = Build(
            [ProfileFixtures.Find("""{"status":"paid","customerId":7}""", plan: "IXSCAN { status: 1 }", docs: 700, keys: 700, returned: 10)],
            Ix.Index("status_1", "status"));

        Assert.Equal("status:1, customerId:1", Ix.Text(Assert.Single(report.Suggestions).Keys));
    }

    [Fact]
    public void A_summary_that_uses_an_index_is_not_flagged_for_its_ratio_alone()
    {
        var report = Build([ProfileFixtures.Aggregate(
            """[{"$match":{"status":"paid"}},{"$group":{"_id":null,"n":{"$sum":1}}}]""", plan: "IXSCAN { status: 1 }", docs: 700, returned: 1)]);

        Assert.Empty(report.Suggestions);
    }

    [Fact]
    public void Shapes_the_advisor_does_not_understand_are_listed_with_the_reason()
    {
        var report = Build([ProfileFixtures.Parsed("query", "\"$or\""), ProfileFixtures.Parsed("query", "$regularExpression")]);

        Assert.Empty(report.Suggestions);
        Assert.Equal(2, report.Declined.Count);
        Assert.Contains(report.Declined, d => d.Reason.Contains("$or"));
        Assert.Contains(report.Declined, d => d.Reason.Contains("regular expression"));
    }

    [Fact]
    public void Search_queries_are_left_out_altogether()
    {
        var report = Build([ProfileFixtures.Aggregate("""[{"$search":{"text":{"query":"x","path":"name"}}}]""", plan: null)]);

        Assert.Empty(report.Suggestions);
        Assert.Empty(report.Declined);
    }

    [Fact]
    public void A_full_scan_by_design_is_left_out()
    {
        var report = Build([ProfileFixtures.Find("{}")]);

        Assert.Empty(report.Suggestions);
        Assert.Empty(report.Declined);
    }

    [Fact]
    public void A_wasteful_query_that_an_existing_index_should_serve_is_listed_as_already_covered()
    {
        var report = Build([ProfileFixtures.Find("""{"customerId":7}""")], Ix.Index("customerId_1", "customerId"));

        Assert.Empty(report.Suggestions);
        var covered = Assert.Single(report.AlreadyCovered);
        Assert.Equal("customerId_1", covered.IndexName);
    }

    [Fact]
    public void Indexes_of_another_collection_do_not_count()
    {
        var log = new SlowQueryLog();
        log.Add(ProfileFixtures.Find("""{"customerId":7}"""));
        var report = IndexAdviceReport.Build(
            log.Snapshot(),
            [
                new CollectionIndexes("shop", "customers", [Ix.Index("customerId_1", "customerId")]),
                new CollectionIndexes("shop", "orders", [Ix.Id]),
            ], Now);

        Assert.Single(report.Suggestions);
    }

    [Fact]
    public void Unused_and_redundant_indexes_are_part_of_the_report()
    {
        var report = Build([],
            Ix.Index("a_1", "a") with { Ops = 0, Since = Now.AddMinutes(-30) },
            Ix.Index("a_1_b_1", "a", "b") with { Ops = 4, Since = Now.AddMinutes(-30) });

        Assert.Equal("a_1", Assert.Single(report.Unused).Index.Name);
        Assert.Equal("a_1", Assert.Single(report.Redundant).Index.Name);
    }

    [Fact]
    public void Create_command_escapes_names()
    {
        var op = ProfileFixtures.Find("""{"we\"ird":1}""");

        var command = Assert.Single(Build([op]).Suggestions).CreateCommand;
        Assert.Contains("""{ "we\"ird": 1 }""", command);
    }

    [Fact]
    public void A_namespace_that_is_not_a_regular_collection_is_declined()
    {
        // Views and time-series collections are not in the catalog. An index cannot be created on a view,
        // and time-series counts are per bucket, so the usual advice does not apply.
        var report = Build([ProfileFixtures.Find("""{"a":1}""", ns: "shop.paidView")]);

        Assert.Empty(report.Suggestions);
        Assert.Contains("view", Assert.Single(report.Declined).Reason);
    }

    [Fact]
    public void A_pipeline_that_writes_its_result_through_an_index_is_not_flagged()
    {
        var op = ProfileEntryParser.Parse(
            """{"op":"insert","ns":"shop.orders","command":{"aggregate":"orders","pipeline":[{"$match":{"cust":"c30"}},{"$out":"copy"}],"cursor":{}},"keysExamined":25,"docsExamined":25,"nreturned":0,"ninserted":25,"planSummary":"IXSCAN { cust: 1 }","ts":{"$date":"2026-12-21T05:00:00Z"}}""")!;

        var report = Build([op], Ix.Index("cust_1", "cust"));

        Assert.Empty(report.AlreadyCovered);
        Assert.Empty(report.Suggestions);
    }

    [Fact]
    public void Shapes_that_reach_the_same_index_for_different_reasons_each_show_their_reason()
    {
        var report = Build([
            ProfileFixtures.Parsed("command", "\"distinct\""),
            ProfileFixtures.Find("""{"customerId":1,"status":"new"}"""),
        ]);

        var suggestion = Assert.Single(report.Suggestions);
        Assert.Equal("equality on customerId; distinct on status, or equality on customerId, status", suggestion.Why);
    }

    // Merging

    [Fact]
    public void Equality_fields_in_a_different_order_need_the_same_index()
    {
        var report = Build([
            ProfileFixtures.Find("""{"customerId":7,"region":"au"}"""),
            ProfileFixtures.Find("""{"region":"au","customerId":7}"""),
        ]);

        Assert.Equal(2, Assert.Single(report.Suggestions).Queries.Count);
    }

    [Fact]
    public void A_need_that_a_longer_suggestion_serves_joins_it_and_steers_its_field_order()
    {
        var report = Build([
            ProfileFixtures.Find("""{"status":"paid","customerId":7}""", sort: """{"createdAt":-1}""", sortStage: true),
            ProfileFixtures.Find("""{"customerId":7}"""),
        ]);

        var suggestion = Assert.Single(report.Suggestions);
        Assert.Equal("customerId:1, status:1, createdAt:-1", Ix.Text(suggestion.Keys));
        Assert.Equal(2, suggestion.Queries.Count);
    }

    [Fact]
    public void Needs_no_single_index_can_serve_stay_apart()
    {
        var report = Build([
            ProfileFixtures.Find("""{"a":1,"b":1}"""),
            ProfileFixtures.Find("""{"a":1}"""),
            ProfileFixtures.Find("""{"b":1}"""),
        ]);

        Assert.Equal(["a:1, b:1", "b:1"], report.Suggestions.Select(s => Ix.Text(s.Keys)).Order());
    }

    [Fact]
    public void The_same_fields_in_different_databases_are_separate_suggestions()
    {
        var log = new SlowQueryLog();
        log.Add(ProfileFixtures.Find("""{"a":1}"""));
        log.Add(ProfileFixtures.Find("""{"a":1}""", ns: "crm.orders"));
        var report = IndexAdviceReport.Build(log.Snapshot(),
            [new CollectionIndexes("shop", "orders", [Ix.Id]), new CollectionIndexes("crm", "orders", [Ix.Id])], Now);

        Assert.Equal(["crm", "shop"], report.Suggestions.Select(s => s.Database).Order());
    }

    [Fact]
    public void Traffic_from_mongot_and_the_backup_tools_gets_no_advice()
    {
        var report = Build([
            ProfileFixtures.Find("""{"a":1}""", app: "mongot steady state sync"),
            ProfileFixtures.Find("""{"b":1}""", app: "mongodump"),
        ]);

        Assert.Empty(report.Suggestions);
        Assert.Empty(report.Declined);
    }
}
