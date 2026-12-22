using DbOversight.Core.QueryCheck;
using DbOversight.Core.Tests.Queries;

namespace DbOversight.Core.Tests.QueryCheck;

/// <summary>Plan summaries and counts here are what MongoDB 9.0.9 recorded for these queries.</summary>
public class CollectionScanRuleTests
{
    private const string PipelineLookup =
        """{"$lookup":{"from":"b","let":{"c":"$k"},"pipeline":[{"$match":{"$expr":{"$eq":["$k","$$c"]}}}],"as":"x"}}""";
    private const string PlainLookup = """{"$lookup":{"from":"b","localField":"k","foreignField":"k","as":"x"}}""";
    private const string GraphLookup =
        """{"$graphLookup":{"from":"b","startWith":"$k","connectFromField":"n","connectToField":"k","as":"x"}}""";

    [Theory]
    [InlineData("""{"c":1}""", null, "COLLSCAN", ScanVerdict.Scan)]
    [InlineData("{}", """{"t":1}""", "COLLSCAN", ScanVerdict.Scan)]
    [InlineData("""{"$or":[{"k":1},{"n":2}]}""", null, "COLLSCAN", ScanVerdict.Scan)]
    [InlineData("{}", null, "COLLSCAN", ScanVerdict.WholeCollection)]
    [InlineData("""{"c":1}""", null, "IXSCAN { c: 1 }", ScanVerdict.None)]
    [InlineData("""{"c":1}""", null, "IXSCAN { COLLSCAN: 1 }", ScanVerdict.None)]
    [InlineData("""{"c":1}""", null, "EOF", ScanVerdict.None)]
    [InlineData("""{"_id":1}""", null, "EXPRESS_IXSCAN { _id: 1 }", ScanVerdict.None)]
    public void Finds(string filter, string? sort, string plan, ScanVerdict expected) =>
        Assert.Equal(expected, CollectionScanRule.Judge(ProfileFixtures.Find(filter, sort, plan)).Verdict);

    [Theory]
    [InlineData("""[{"$match":{"c":1}}]""", ScanVerdict.Scan)]
    [InlineData("""[{"$project":{"c":1}},{"$match":{"c":1}}]""", ScanVerdict.Scan)]
    [InlineData("""[{"$sort":{"t":1}}]""", ScanVerdict.Scan)]
    [InlineData("""[]""", ScanVerdict.WholeCollection)]
    [InlineData("""[{"$match":{}},{"$group":{"_id":1,"n":{"$sum":1}}}]""", ScanVerdict.WholeCollection)] // countDocuments({})
    [InlineData("""[{"$group":{"_id":"$c","n":{"$sum":1}}},{"$match":{"n":{"$gt":5}}}]""", ScanVerdict.WholeCollection)]
    [InlineData("""[{"$unionWith":"b"}]""", ScanVerdict.WholeCollection)]
    [InlineData("""[{"$changeStream":{}},{"$match":{"operationType":"insert"}}]""", ScanVerdict.None)]
    public void Pipelines_that_scan(string pipeline, ScanVerdict expected) =>
        Assert.Equal(expected, CollectionScanRule.Judge(ProfileFixtures.Aggregate(pipeline)).Verdict);

    [Theory]
    [InlineData(PlainLookup, "COLLSCAN, COLLSCAN", 100, ScanVerdict.Scan)]
    [InlineData(PlainLookup, "COLLSCAN, IXSCAN { k: 1 }", 100, ScanVerdict.WholeCollection)]
    [InlineData(PipelineLookup, "COLLSCAN", 2550, ScanVerdict.Scan)]
    [InlineData(GraphLookup, "COLLSCAN", 2550, ScanVerdict.Scan)]
    public void Unfiltered_joins(string join, string plan, long docs, ScanVerdict expected) =>
        Assert.Equal(expected, CollectionScanRule.Judge(ProfileFixtures.Aggregate($"[{join}]", plan, docs)).Verdict);

    [Theory]
    [InlineData(PipelineLookup, 459, 9, ScanVerdict.Scan)]
    [InlineData(GraphLookup, 459, 9, ScanVerdict.Scan)]
    [InlineData("""{"$unionWith":{"coll":"b","pipeline":[{"$match":{"n":3}}]}}""", 51, 1, ScanVerdict.Scan)]
    [InlineData(PipelineLookup, 18, 18, ScanVerdict.None)]
    [InlineData(GraphLookup, 18, 18, ScanVerdict.None)]
    public void A_joined_scan_the_plan_summary_hides_shows_in_the_counts(string join, long docs, long keys, ScanVerdict expected)
    {
        var op = ProfileFixtures.Aggregate($$"""[{"$match":{"k":{"$gt":40} } },{{join}} ]""", "IXSCAN { k: 1 }", docs) with { KeysExamined = keys };
        Assert.Equal(expected, CollectionScanRule.Judge(op).Verdict);
    }

    [Fact]
    public void The_joined_collection_is_named()
    {
        var (_, note) = CollectionScanRule.Judge(ProfileFixtures.Aggregate($"[{PlainLookup}]", "COLLSCAN, COLLSCAN"));
        Assert.Equal("A joined collection was scanned (b). Check that the fields it is joined on have an index.", note);
    }

    [Fact]
    public void A_search_query_reads_documents_without_index_keys_and_that_is_no_scan()
    {
        var op = ProfileFixtures.Aggregate($$"""[{"$search":{"text":{"query":"a","path":"b"} } },{{PlainLookup}} ]""", null, 20);
        Assert.Equal(ScanVerdict.None, CollectionScanRule.Judge(op).Verdict);
    }
}
