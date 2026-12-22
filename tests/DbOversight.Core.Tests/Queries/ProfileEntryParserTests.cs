using DbOversight.Core.Queries;

namespace DbOversight.Core.Tests.Queries;

public class ProfileEntryParserTests
{
    [Fact]
    public void Find_entry_carries_namespace_counts_plan_and_time()
    {
        var op = ProfileFixtures.Parsed("query", "\"filter\":{\"customerId\":7},\"$readPreference\"");

        Assert.Equal("shop", op.Database);
        Assert.Equal("orders", op.Collection);
        Assert.Equal(QueryKind.Find, op.Kind);
        Assert.Equal(2000, op.DocsExamined);
        Assert.Equal(0, op.KeysExamined);
        Assert.Equal(40, op.Returned);
        Assert.Equal("COLLSCAN", op.PlanSummary);
        Assert.Equal(0.691, op.Millis, 3);
        Assert.Equal("mongosh 2.3.8", op.AppName);
        Assert.Equal(new DateTimeOffset(2026, 12, 21, 4, 50, 49, 419, TimeSpan.Zero), op.Timestamp);
        Assert.Equal("6C6B5D8D89DA51AFEB6AA5C60846A2E98276A9A7EF7382C977AC0D2DDD6D04E2", op.ServerShapeHash);
        Assert.Equal("""{"customerId":7}""", op.Filter!.ToJsonString());
        Assert.False(op.IsGetMore);
    }

    [Fact]
    public void Find_with_sort_reports_the_sort_and_the_in_memory_sort_flag()
    {
        var op = ProfileFixtures.Parsed("query", "\"sort\":{\"createdAt\":-1}");

        Assert.Equal("""{"createdAt":-1}""", op.Sort!.ToJsonString());
        Assert.True(op.HasSortStage);
    }

    [Fact]
    public void GetMore_takes_its_query_from_the_originating_command()
    {
        var op = ProfileFixtures.Parsed("getmore", "\"status\":\"paid\"");

        Assert.True(op.IsGetMore);
        Assert.Equal(QueryKind.Find, op.Kind);
        Assert.Equal("""{"status":"paid"}""", op.Filter!.ToJsonString());
        Assert.Equal(566, op.Returned);
    }

    [Fact]
    public void Aggregate_entry_exposes_its_pipeline()
    {
        var op = ProfileFixtures.Parsed("command", "\"$sort\":{\"total\":-1}");

        Assert.Equal(QueryKind.Aggregate, op.Kind);
        Assert.Equal(3, op.Pipeline!.Count);
        Assert.False(op.IsSearch);
    }

    [Fact]
    public void Distinct_uses_its_query_as_the_filter()
    {
        var op = ProfileFixtures.Parsed("command", "\"distinct\"");

        Assert.Equal(QueryKind.Distinct, op.Kind);
        Assert.Equal("""{"customerId":5}""", op.Filter!.ToJsonString());
    }

    [Fact]
    public void Update_counts_matched_documents_as_returned()
    {
        var op = ProfileFixtures.Parsed("update", "\"customerId\":12");

        Assert.Equal(QueryKind.Update, op.Kind);
        Assert.Equal("""{"customerId":12}""", op.Filter!.ToJsonString());
        Assert.Equal(40, op.Returned);
        Assert.Equal(2000, op.DocsExamined);
    }

    [Fact]
    public void Delete_counts_deleted_documents_as_returned()
    {
        var op = ProfileFixtures.Parsed("remove", "n1999");

        Assert.Equal(QueryKind.Delete, op.Kind);
        Assert.Equal(1, op.Returned);
        Assert.Equal("""{"name":"n1999"}""", op.Filter!.ToJsonString());
    }

    [Fact]
    public void FindAndModify_reads_query_and_sort()
    {
        var op = ProfileFixtures.Parsed("command", "\"findAndModify\"");

        Assert.Equal(QueryKind.FindAndModify, op.Kind);
        Assert.Equal("""{"customerId":13}""", op.Filter!.ToJsonString());
        Assert.Equal("""{"total":-1}""", op.Sort!.ToJsonString());
    }

    [Fact]
    public void Collation_is_noticed()
    {
        Assert.True(ProfileFixtures.Parsed("query", "\"collation\"").HasCollation);
        Assert.False(ProfileFixtures.Parsed("query", "\"_id\":5").HasCollation);
    }

    [Theory]
    [InlineData("$search")]
    [InlineData("$vectorSearch")]
    [InlineData("$searchMeta")]
    public void Pipeline_that_starts_with_a_search_stage_is_a_search_query(string stage)
    {
        var op = ProfileFixtures.Aggregate("[{\"" + stage + "\":" + """{"index":"default","text":{"query":"x","path":"name"}}},{"$limit":5}]""", plan: null);

        Assert.True(op.IsSearch);
        Assert.Null(op.PlanSummary);
    }

    [Theory]
    [InlineData("""{"op":"insert","ns":"shop.orders","command":{"insert":"orders"},"ts":{"$date":"2026-12-21T05:00:00Z"}}""")]
    [InlineData("""{"op":"command","ns":"shop.orders","command":{"createIndexes":"orders"},"ts":{"$date":"2026-12-21T05:00:00Z"}}""")]
    [InlineData("""{"op":"query","ns":"shop.system.profile","command":{"find":"system.profile","filter":{}},"ts":{"$date":"2026-12-21T05:00:00Z"}}""")]
    [InlineData("""{"op":"query","ns":"admin.system.users","command":{"find":"system.users","filter":{}},"ts":{"$date":"2026-12-21T05:00:00Z"}}""")]
    [InlineData("""{"op":"query","ns":"local.oplog.rs","command":{"find":"oplog.rs","filter":{}},"ts":{"$date":"2026-12-21T05:00:00Z"}}""")]
    [InlineData("""{"op":"getmore","ns":"shop.orders","command":{"getMore":1,"collection":"orders"},"ts":{"$date":"2026-12-21T05:00:00Z"}}""")]
    [InlineData("""not json""")]
    [InlineData("""{"op":"query"}""")]
    public void Entries_that_are_not_user_queries_are_ignored(string json)
    {
        Assert.Null(ProfileEntryParser.Parse(json));
    }

    [Fact]
    public void Collection_names_may_contain_dots()
    {
        var op = ProfileFixtures.Find("""{"a":1}""", ns: "shop.orders.archive");

        Assert.Equal("shop", op.Database);
        Assert.Equal("orders.archive", op.Collection);
    }

    [Fact]
    public void Timestamp_written_as_epoch_milliseconds_is_understood()
    {
        var op = ProfileEntryParser.Parse(
            """{"op":"query","ns":"shop.orders","command":{"find":"orders","filter":{"a":1}},"docsExamined":{"$numberLong":"5"},"nreturned":1,"ts":{"$date":{"$numberLong":"1797829200000"}}}""");

        Assert.Equal(DateTimeOffset.FromUnixTimeMilliseconds(1797829200000), op!.Timestamp);
        Assert.Equal(5, op.DocsExamined);
    }

    [Fact]
    public void Every_captured_query_entry_parses()
    {
        Assert.Equal(22, ProfileFixtures.All().Count());
    }

    // Found by checking against a live MongoDB 9.0.9

    [Fact]
    public void Update_with_a_sort_reports_the_sort()
    {
        var op = ProfileEntryParser.Parse(
            """{"op":"update","ns":"shop.orders","command":{"q":{"status":"paid"},"u":{"$set":{"f":1}},"sort":{"total":-1},"multi":false,"upsert":false},"docsExamined":5000,"nMatched":1,"hasSortStage":true,"planSummary":"COLLSCAN","ts":{"$date":"2026-12-21T05:00:00Z"}}""");

        Assert.Equal("""{"total":-1}""", op!.Sort!.ToJsonString());
    }

    [Theory]
    [InlineData("""{"$out":"copy"}""")]
    [InlineData("""{"$merge":{"into":"copy"}}""")]
    public void Pipeline_that_writes_its_result_counts_written_documents_as_returned(string lastStage)
    {
        var op = ProfileEntryParser.Parse(
            """{"op":"insert","ns":"shop.orders","command":{"aggregate":"orders","pipeline":[{"$match":{"cust":"c30"}},STAGE],"cursor":{}},"keysExamined":25,"docsExamined":25,"nreturned":0,"ninserted":20,"nMatched":5,"planSummary":"IXSCAN { cust: 1 }","ts":{"$date":"2026-12-21T05:00:00Z"}}"""
                .Replace("STAGE", lastStage));

        Assert.Equal(QueryKind.Aggregate, op!.Kind);
        Assert.Equal(25, op.Returned);
    }

    [Fact]
    public void Hint_is_noticed()
    {
        Assert.True(ProfileFixtures.Find("""{"a":1}""", extra: "\"hint\":{\"_id\":1}").HasHint);
        Assert.True(ProfileFixtures.Find("""{"a":1}""", extra: "\"hint\":\"a_1\"").HasHint);
        Assert.False(ProfileFixtures.Find("""{"a":1}""").HasHint);
    }

    [Fact]
    public void Distinct_reports_its_key()
    {
        Assert.Equal("status", ProfileFixtures.Parsed("command", "\"distinct\"").DistinctKey);
    }
}

public class ClientBulkWriteTests
{
    // Entries as MongoDB 9.0.9 records them for the client-level bulkWrite command.
    [Theory]
    [InlineData("""{"update":0,"filter":{"n":2},"multi":false,"updateMods":{"$set":{"q":1}}}""", QueryKind.Update, 3)]
    [InlineData("""{"delete":0,"filter":{"n":2},"multi":false}""", QueryKind.Delete, 4)]
    public void Updates_and_deletes_are_read(string command, QueryKind kind, long returned)
    {
        var op = ProfileEntryParser.Parse($$"""{"op":"bulkWrite","ns":"shop.a","command":{{command}},"planSummary":"COLLSCAN","docsExamined":5,"nMatched":3,"ndeleted":4}""");
        Assert.Equal((kind, returned, """{"n":2}"""), (op!.Kind, op.Returned, op.Filter!.ToJsonString()));
    }

    [Fact]
    public void Inserts_are_not_queries() =>
        Assert.Null(ProfileEntryParser.Parse("""{"op":"bulkWrite","ns":"shop.a","command":{"insert":0,"documents":[{"a":1}]}}"""));
}
