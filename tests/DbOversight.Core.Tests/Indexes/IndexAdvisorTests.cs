using DbOversight.Core.Indexes;
using DbOversight.Core.Queries;
using DbOversight.Core.Tests.Queries;

namespace DbOversight.Core.Tests.Indexes;

public class IndexAdvisorTests
{
    private static IndexAdvice Advise(ProfiledOperation op, params IndexInfo[] existing) =>
        IndexAdvisor.Advise(QueryShape.From(op), [Ix.Id, .. existing]);

    private static string Suggested(ProfiledOperation op, params IndexInfo[] existing) =>
        Ix.Text(Assert.IsType<IndexAdvice.Suggest>(Advise(op, existing)).Keys);

    private static string DeclineReason(ProfiledOperation op) =>
        Assert.IsType<IndexAdvice.Declined>(Advise(op)).Reason;

    // Equality, sort, range ordering

    [Fact]
    public void Single_equality_suggests_that_field()
    {
        Assert.Equal("customerId:1", Suggested(ProfileFixtures.Find("""{"customerId":7}""")));
    }

    [Fact]
    public void Equality_fields_come_first_then_sort_then_range()
    {
        var op = ProfileFixtures.Find("""{"total":{"$gt":100},"customerId":7}""", sort: """{"createdAt":-1}""");

        Assert.Equal("customerId:1, createdAt:-1, total:1", Suggested(op));
    }

    [Fact]
    public void Explicit_eq_is_equality()
    {
        Assert.Equal("a:1, b:1", Suggested(ProfileFixtures.Find("""{"b":{"$gte":1,"$lt":9},"a":{"$eq":5}}""")));
    }

    [Fact]
    public void Typed_values_such_as_dates_are_ordinary_values()
    {
        var op = ProfileFixtures.Find("""{"createdAt":{"$gte":{"$date":"2026-01-01T00:00:00Z"}},"owner":{"$oid":"64b7f0c2a1b2c3d4e5f60718"}}""");

        Assert.Equal("owner:1, createdAt:1", Suggested(op));
    }

    [Fact]
    public void Top_level_and_is_flattened()
    {
        var op = ProfileFixtures.Find("""{"$and":[{"a":1},{"b":{"$gt":2}},{"$and":[{"c":3}]}]}""");

        Assert.Equal("a:1, c:1, b:1", Suggested(op));
    }

    [Fact]
    public void Multi_field_sort_keeps_its_order_and_directions()
    {
        var op = ProfileFixtures.Find("""{"a":1}""", sort: """{"x":1,"y":-1}""");

        Assert.Equal("a:1, x:1, y:-1", Suggested(op));
    }

    [Fact]
    public void A_sort_field_that_is_pinned_by_equality_is_not_repeated()
    {
        var op = ProfileFixtures.Find("""{"a":1,"b":2}""", sort: """{"a":1,"c":-1}""");

        Assert.Equal("a:1, b:1, c:-1", Suggested(op));
    }

    [Fact]
    public void A_range_on_the_sort_field_uses_the_sort_position()
    {
        var op = ProfileFixtures.Find("""{"a":1,"t":{"$gt":5}}""", sort: """{"t":-1}""");

        Assert.Equal("a:1, t:-1", Suggested(op));
    }

    [Fact]
    public void Sort_without_a_filter_suggests_the_sort()
    {
        Assert.Equal("createdAt:-1", Suggested(ProfileFixtures.Find("{}", sort: """{"createdAt":-1}""", sortStage: true)));
    }

    [Fact]
    public void In_without_a_sort_counts_as_equality()
    {
        Assert.Equal("status:1, total:1", Suggested(ProfileFixtures.Find("""{"total":{"$lt":5},"status":{"$in":["new","paid"]}}""")));
    }

    [Fact]
    public void Negative_and_existence_tests_do_not_earn_a_key()
    {
        var op = ProfileFixtures.Find("""{"a":1,"b":{"$ne":2},"c":{"$exists":true},"d":{"$nin":[1,2]}}""");

        var advice = Assert.IsType<IndexAdvice.Suggest>(Advise(op));
        Assert.Equal("a:1", Ix.Text(advice.Keys));
        Assert.Contains("b, c, d", advice.Note);
    }

    [Fact]
    public void Dotted_paths_are_kept_whole()
    {
        Assert.Equal("address.city:1", Suggested(ProfileFixtures.Find("""{"address.city":"Perth"}""")));
    }

    // Every kind of operation

    [Fact]
    public void Aggregate_uses_leading_match_and_the_sort_after_it()
    {
        var op = ProfileFixtures.Aggregate("""[{"$match":{"customerId":9}},{"$match":{"total":{"$gt":1}}},{"$sort":{"createdAt":-1}},{"$limit":3}]""");

        Assert.Equal("customerId:1, createdAt:-1, total:1", Suggested(op));
    }

    [Fact]
    public void Aggregate_sort_after_another_stage_is_not_used()
    {
        var op = ProfileFixtures.Aggregate("""[{"$match":{"customerId":9}},{"$group":{"_id":"$status"}},{"$sort":{"_id":1}}]""");

        Assert.Equal("customerId:1", Suggested(op));
    }

    [Fact]
    public void Update_delete_distinct_and_findAndModify_use_their_filters()
    {
        Assert.Equal("customerId:1", Suggested(ProfileFixtures.Parsed("update", "\"customerId\":12")));
        Assert.Equal("name:1", Suggested(ProfileFixtures.Parsed("remove", "n1999")));
        Assert.Equal("customerId:1, total:-1", Suggested(ProfileFixtures.Parsed("command", "\"findAndModify\"")));
    }

    // Declining

    [Theory]
    [InlineData("""{"$or":[{"a":1},{"b":2}]}""", "$or")]
    [InlineData("""{"$nor":[{"a":1}]}""", "$nor")]
    [InlineData("""{"a":1,"$expr":{"$gt":["$x","$y"]}}""", "$expr")]
    [InlineData("""{"$text":{"$search":"coffee"}}""", "$text")]
    [InlineData("""{"$and":[{"a":1},{"$or":[{"b":1},{"c":1}]}]}""", "$or")]
    [InlineData("""{"a":{"$not":{"$gt":5}}}""", "$not")]
    [InlineData("""{"a":{"$mod":[4,0]}}""", "$mod")]
    [InlineData("""{"loc":{"$near":{"$geometry":{"type":"Point","coordinates":[1,2]}}}}""", "$near")]
    public void Operators_the_advisor_does_not_model_are_declined_by_name(string filter, string expected)
    {
        Assert.Contains(expected, DeclineReason(ProfileFixtures.Find(filter)));
    }

    [Theory]
    [InlineData("""{"name":{"$regularExpression":{"pattern":"^n1","options":""}}}""")]
    [InlineData("""{"name":{"$regex":"^n1"}}""")]
    [InlineData("""{"name":{"$regex":"^n1","$options":"i"}}""")]
    [InlineData("""{"name":{"$in":["a",{"$regularExpression":{"pattern":"^b","options":""}}]}}""")]
    public void Regex_is_declined(string filter)
    {
        Assert.Contains("regular expression", DeclineReason(ProfileFixtures.Find(filter)));
    }

    [Theory]
    [InlineData("""{"tags":["a","b"]}""")]
    [InlineData("""{"tags":{"$all":["a","b"]}}""")]
    [InlineData("""{"tags":{"$size":2}}""")]
    [InlineData("""{"items":{"$elemMatch":{"sku":"x","qty":{"$gt":1}}}}""")]
    [InlineData("""{"tags":{"$eq":["a"]}}""")]
    [InlineData("""{"tags":{"$in":[["a","b"]]}}""")]
    [InlineData("""{"items.0.sku":"x"}""")]
    public void Array_queries_are_declined(string filter)
    {
        Assert.Contains("array", DeclineReason(ProfileFixtures.Find(filter)));
    }

    [Fact]
    public void In_with_a_sort_is_declined()
    {
        var reason = DeclineReason(ProfileFixtures.Parsed("query", "\"$in\":[1,2,3]"));

        Assert.Contains("$in", reason);
        Assert.Contains("sort", reason);
    }

    [Fact]
    public void Collation_is_declined()
    {
        Assert.Contains("collation", DeclineReason(ProfileFixtures.Parsed("query", "\"collation\"")));
    }

    [Theory]
    [InlineData("""{"score":{"$meta":"textScore"}}""")]
    [InlineData("""{"$natural":-1}""")]
    public void Sorts_that_are_not_plain_field_orders_are_declined(string sort)
    {
        Assert.Contains("sort", DeclineReason(ProfileFixtures.Find("""{"a":1}""", sort: sort)));
    }

    [Fact]
    public void Search_queries_are_declined_because_search_indexes_serve_them()
    {
        var op = ProfileFixtures.Aggregate("""[{"$search":{"text":{"query":"x","path":"name"}}}]""", plan: null);

        Assert.Contains("search index", DeclineReason(op));
    }

    [Theory]
    [InlineData("""[{"$group":{"_id":"$status","n":{"$sum":1}}}]""")]
    [InlineData("""[{"$project":{"a":1}},{"$match":{"a":1}}]""")]
    [InlineData("""[{"$unwind":"$tags"},{"$match":{"tags":"a"}}]""")]
    public void Pipelines_that_do_not_start_with_match_or_sort_are_declined(string pipeline)
    {
        Assert.Contains("$match", DeclineReason(ProfileFixtures.Aggregate(pipeline)));
    }

    [Fact]
    public void Only_negative_tests_are_declined()
    {
        Assert.Contains("$ne", DeclineReason(ProfileFixtures.Find("""{"a":{"$ne":1}}""")));
    }

    // Nothing to do

    [Fact]
    public void Empty_query_without_sort_needs_no_index()
    {
        Assert.IsType<IndexAdvice.NotNeeded>(Advise(ProfileFixtures.Find("{}")));
        Assert.IsType<IndexAdvice.NotNeeded>(Advise(ProfileFixtures.Aggregate("[]")));
    }

    [Fact]
    public void Equality_on_id_is_already_served_by_the_id_index()
    {
        var advice = Assert.IsType<IndexAdvice.Covered>(Advise(ProfileFixtures.Find("""{"_id":5,"status":"new"}""")));

        Assert.Equal("_id_", advice.IndexName);
    }

    // Existing indexes

    [Fact]
    public void An_existing_index_with_the_same_keys_covers_the_query()
    {
        var op = ProfileFixtures.Find("""{"customerId":7,"total":{"$gt":1}}""", sort: """{"createdAt":-1}""");

        var advice = Assert.IsType<IndexAdvice.Covered>(Advise(op, Ix.Index("by_customer", "customerId", "-createdAt", "total")));
        Assert.Equal("by_customer", advice.IndexName);
    }

    [Fact]
    public void A_longer_index_covers_when_the_suggestion_is_its_prefix()
    {
        Assert.IsType<IndexAdvice.Covered>(Advise(ProfileFixtures.Find("""{"a":1}"""), Ix.Index("a_b", "a", "b")));
    }

    [Fact]
    public void Equality_fields_may_be_in_any_order_in_the_existing_index()
    {
        var op = ProfileFixtures.Find("""{"a":1,"b":2}""", sort: """{"c":1}""");

        Assert.IsType<IndexAdvice.Covered>(Advise(op, Ix.Index("b_a_c", "b", "a", "c")));
    }

    [Fact]
    public void An_index_that_walks_backwards_gives_the_same_sort()
    {
        var op = ProfileFixtures.Find("""{"a":1}""", sort: """{"x":1,"y":-1}""");

        Assert.IsType<IndexAdvice.Covered>(Advise(op, Ix.Index("rev", "a", "-x", "y")));
        Assert.IsType<IndexAdvice.Suggest>(Advise(op, Ix.Index("mixed", "a", "x", "y")));
    }

    [Fact]
    public void An_index_on_only_some_of_the_fields_does_not_cover()
    {
        var op = ProfileFixtures.Find("""{"customerId":7}""", sort: """{"total":1}""");

        Assert.Equal("customerId:1, total:1", Suggested(op, Ix.Index("customerId_1", "customerId")));
    }

    [Fact]
    public void An_index_with_the_fields_in_the_wrong_roles_does_not_cover()
    {
        var op = ProfileFixtures.Find("""{"a":1,"r":{"$gt":1}}""", sort: """{"s":1}""");

        Assert.IsType<IndexAdvice.Suggest>(Advise(op, Ix.Index("a_r_s", "a", "r", "s")));
    }

    public static TheoryData<IndexInfo> IndexesThatCannotServeEveryQuery => new()
    {
        Ix.Index("partial", "a") with { Partial = true },
        Ix.Index("sparse", "a") with { Sparse = true },
        Ix.Index("collated", "a") with { HasCollation = true },
        new IndexInfo { Name = "hashed", Keys = [new IndexKey("a", "hashed")] },
        new IndexInfo { Name = "text", Keys = [new IndexKey("a", "text")] },
        new IndexInfo { Name = "wild", Keys = [new IndexKey("$**", "1")] },
    };

    [Theory]
    [MemberData(nameof(IndexesThatCannotServeEveryQuery))]
    public void Special_indexes_are_not_counted_as_covering(IndexInfo index)
    {
        Assert.IsType<IndexAdvice.Suggest>(Advise(ProfileFixtures.Find("""{"a":1}"""), index));
    }

    [Fact]
    public void A_hidden_index_with_the_right_fields_is_pointed_out_instead_of_suggesting_a_copy()
    {
        var hidden = Ix.Index("a_1", "a") with { Hidden = true };
        var query = ProfileFixtures.Find("""{"a":1}""");

        Assert.Equal("a_1", Assert.IsType<IndexAdvice.CoveredByHidden>(Advise(query, hidden)).IndexName);
        Assert.Equal("a_1_b_1", Assert.IsType<IndexAdvice.Covered>(Advise(query, hidden, Ix.Index("a_1_b_1", "a", "b"))).IndexName);
        Assert.IsType<IndexAdvice.Suggest>(Advise(query, hidden with { Partial = true }));
    }

    [Fact]
    public void Suggestion_explains_the_role_of_each_field()
    {
        var op = ProfileFixtures.Find("""{"customerId":7,"total":{"$gt":1}}""", sort: """{"createdAt":-1}""");

        var advice = Assert.IsType<IndexAdvice.Suggest>(Advise(op));
        Assert.Equal("equality on customerId; sort on createdAt; range on total", advice.Why);
    }

    // Found by checking against a live MongoDB 9.0.9

    [Fact]
    public void Match_straight_after_a_leading_sort_is_part_of_the_filter()
    {
        // The server moves the $match ahead of the $sort, so the index should lead with the equality field.
        var op = ProfileFixtures.Aggregate("""[{"$sort":{"created":1}},{"$match":{"status":"shipped"}}]""");

        Assert.Equal("status:1, created:1", Suggested(op));
    }

    [Fact]
    public void Match_after_sort_and_limit_is_not_part_of_the_filter()
    {
        var op = ProfileFixtures.Aggregate("""[{"$sort":{"created":1}},{"$limit":5},{"$match":{"status":"shipped"}}]""");

        Assert.Equal("created:1", Suggested(op));
    }

    [Theory]
    [InlineData("""[{"$match":{"cust":"c1"}},{"$lookup":{"from":"customers","localField":"cust","foreignField":"code","as":"c"}}]""", "customers")]
    [InlineData("""[{"$match":{"cust":"c1"}},{"$graphLookup":{"from":"people","startWith":"$boss","connectFromField":"boss","connectToField":"name","as":"chain"}}]""", "people")]
    [InlineData("""[{"$match":{"cust":"c1"}},{"$unionWith":{"coll":"archive","pipeline":[]}}]""", "archive")]
    [InlineData("""[{"$match":{"cust":"c1"}},{"$unionWith":"archive"}]""", "archive")]
    public void Pipelines_that_read_another_collection_are_declined_and_name_it(string pipeline, string other)
    {
        var reason = DeclineReason(ProfileFixtures.Aggregate(pipeline));

        Assert.Contains(other, reason);
        Assert.Contains("mix", reason);
    }

    [Fact]
    public void Lookup_decline_names_the_foreign_field_to_index()
    {
        var reason = DeclineReason(ProfileFixtures.Aggregate(
            """[{"$lookup":{"from":"customers","localField":"cust","foreignField":"code","as":"c"}}]"""));

        Assert.Contains("customers.code", reason);
    }

    [Fact]
    public void A_hinted_query_is_declined_because_it_will_not_use_another_index()
    {
        Assert.Contains("hint", DeclineReason(ProfileFixtures.Find("""{"cust":"c22"}""", extra: "\"hint\":{\"_id\":1}")));
    }

    [Fact]
    public void In_with_one_value_and_a_sort_is_plain_equality()
    {
        var op = ProfileFixtures.Find("""{"cust":{"$in":["c1"]}}""", sort: """{"created":1}""");

        Assert.Equal("cust:1, created:1", Suggested(op));
    }

    [Fact]
    public void More_than_32_keys_is_declined_because_the_server_rejects_such_an_index()
    {
        var filter = "{" + string.Join(",", Enumerable.Range(0, 33).Select(i => $"\"f{i}\":1")) + "}";

        Assert.Contains("32", DeclineReason(ProfileFixtures.Find(filter)));
    }

    [Fact]
    public void Distinct_adds_its_key_after_the_equality_fields()
    {
        var advice = Assert.IsType<IndexAdvice.Suggest>(Advise(ProfileFixtures.Parsed("command", "\"distinct\"")));

        Assert.Equal("customerId:1, status:1", Ix.Text(advice.Keys));
        Assert.Equal("equality on customerId; distinct on status", advice.Why);
    }

    [Fact]
    public void Update_with_a_sort_gets_the_sort_in_its_index()
    {
        var op = ProfileEntryParser.Parse(
            """{"op":"update","ns":"shop.orders","command":{"q":{"status":"paid"},"u":{"$set":{"f":1}},"sort":{"total":-1},"multi":false},"docsExamined":5000,"nMatched":1,"hasSortStage":true,"planSummary":"COLLSCAN","ts":{"$date":"2026-12-21T05:00:00Z"}}""")!;

        Assert.Equal("status:1, total:-1", Suggested(op));
    }
}
