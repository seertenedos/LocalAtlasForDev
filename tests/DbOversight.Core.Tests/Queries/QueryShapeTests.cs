using DbOversight.Core.Queries;

namespace DbOversight.Core.Tests.Queries;

public class QueryShapeTests
{
    private static QueryShape Shape(ProfiledOperation op) => QueryShape.From(op);

    [Fact]
    public void Queries_that_differ_only_in_values_share_a_shape()
    {
        var a = Shape(ProfileFixtures.Find("""{"customerId":7,"total":{"$gt":100}}"""));
        var b = Shape(ProfileFixtures.Find("""{"customerId":99,"total":{"$gt":5.5}}"""));

        Assert.Equal(a.Key, b.Key);
        Assert.Equal("""{"customerId":"?","total":{"$gt":"?"}}""", a.FilterShape);
    }

    [Fact]
    public void Different_operators_make_different_shapes()
    {
        var a = Shape(ProfileFixtures.Find("""{"total":{"$gt":100}}"""));
        var b = Shape(ProfileFixtures.Find("""{"total":{"$lt":100}}"""));

        Assert.NotEqual(a.Key, b.Key);
    }

    [Fact]
    public void Sort_is_part_of_the_shape()
    {
        var a = Shape(ProfileFixtures.Find("""{"customerId":7}""", sort: """{"total":1}"""));
        var b = Shape(ProfileFixtures.Find("""{"customerId":7}""", sort: """{"total":-1}"""));
        var c = Shape(ProfileFixtures.Find("""{"customerId":7}"""));

        Assert.Equal(3, new[] { a.Key, b.Key, c.Key }.Distinct().Count());
        Assert.Equal("""{"total":1}""", a.SortShape);
    }

    [Fact]
    public void In_lists_of_any_length_share_a_shape()
    {
        var a = Shape(ProfileFixtures.Find("""{"customerId":{"$in":[1,2,3]}}"""));
        var b = Shape(ProfileFixtures.Find("""{"customerId":{"$in":[4]}}"""));

        Assert.Equal(a.Key, b.Key);
        Assert.Equal("""{"customerId":{"$in":["?"]}}""", a.FilterShape);
    }

    [Fact]
    public void Dates_ids_and_other_typed_values_are_placeholders()
    {
        var shape = Shape(ProfileFixtures.Find(
            """{"createdAt":{"$gte":{"$date":"2026-01-01T00:00:00Z"}},"_id":{"$oid":"64b7f0c2a1b2c3d4e5f60718"},"n":{"$numberLong":"5"}}"""));

        Assert.Equal("""{"createdAt":{"$gte":"?"},"_id":"?","n":"?"}""", shape.FilterShape);
    }

    [Fact]
    public void Regex_stays_visible_in_the_shape()
    {
        var shape = Shape(ProfileFixtures.Parsed("query", "$regularExpression"));

        Assert.Equal("""{"name":{"$regex":"?"}}""", shape.FilterShape);
    }

    [Fact]
    public void Logical_operators_keep_their_branches()
    {
        var shape = Shape(ProfileFixtures.Parsed("query", "\"$or\""));

        Assert.Equal("""{"$or":[{"customerId":"?"},{"total":"?"}]}""", shape.FilterShape);
    }

    [Fact]
    public void Namespace_and_kind_separate_shapes()
    {
        var find = Shape(ProfileFixtures.Find("""{"customerId":7}"""));
        var other = Shape(ProfileFixtures.Find("""{"customerId":7}""", ns: "shop.customers"));
        var update = Shape(ProfileFixtures.Parsed("update", "\"customerId\":12"));

        Assert.NotEqual(find.Key, other.Key);
        Assert.NotEqual(find.Key, update.Key);
    }

    [Fact]
    public void GetMore_has_the_shape_of_the_query_that_opened_the_cursor()
    {
        var first = Shape(ProfileFixtures.Parsed("query", "\"filter\":{\"status\":\"paid\"}"));
        var more = Shape(ProfileFixtures.Parsed("getmore", "\"status\":\"paid\""));

        Assert.Equal(first.Key, more.Key);
    }

    [Fact]
    public void Pipeline_shape_keeps_stages_and_field_references_but_not_values()
    {
        var shape = Shape(ProfileFixtures.Aggregate(
            """[{"$match":{"customerId":9}},{"$group":{"_id":"$status","n":{"$sum":1}}},{"$sort":{"n":-1}},{"$limit":3}]"""));

        Assert.Equal(
            """[{"$match":{"customerId":"?"}},{"$group":{"_id":"$status","n":{"$sum":"?"}}},{"$sort":{"n":-1}},{"$limit":"?"}]""",
            shape.PipelineShape);
    }

    [Fact]
    public void Collation_separates_shapes()
    {
        var plain = Shape(ProfileFixtures.Find("""{"customerId":3}"""));
        var collated = Shape(ProfileFixtures.Find("""{"customerId":3}""", extra: "\"collation\":{\"locale\":\"en\",\"strength\":2}"));

        Assert.NotEqual(plain.Key, collated.Key);
        Assert.True(collated.HasCollation);
    }

    [Fact]
    public void Summary_reads_like_a_shell_command()
    {
        var find = Shape(ProfileFixtures.Find("""{"customerId":7}""", sort: """{"total":1}"""));
        var agg = Shape(ProfileFixtures.Aggregate("""[{"$match":{"customerId":9}}]"""));

        Assert.Equal("""find {"customerId":"?"} sort {"total":1}""", find.Summary);
        Assert.Equal("""aggregate [{"$match":{"customerId":"?"}}]""", agg.Summary);
    }
}
