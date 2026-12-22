using DbOversight.Core.Search;
using MongoDB.Bson;

namespace DbOversight.Core.Tests.Search;

public class SearchTimingTests
{
    // Both trimmed from real explain output: mongod 9.0.9, mongot 1.80.0.
    private const string Text = """
        { "stages": [
          { "$_internalSearchMongotRemote": { "explain": {
              "query": { "type": "BooleanQuery",
                "args": { "must": [], "should": [
                  { "type": "TermQuery", "args": { "path": "_id", "value": "red" }, "stats": { "context": { "millisElapsed": 0.25 }, "match": { "millisElapsed": 0 }, "score": { "millisElapsed": 0 } } },
                  { "type": "TermQuery", "args": { "path": "desc", "value": "red" }, "stats": { "context": { "millisElapsed": 0.75 }, "match": { "millisElapsed": 0.212035 }, "score": { "millisElapsed": 0 } } } ] },
                "stats": { "context": { "millisElapsed": 0.863071 }, "match": { "millisElapsed": 0 }, "score": { "millisElapsed": 0 } } },
              "collectors": { "allCollectorStats": { "millisElapsed": 0.31587 } },
              "highlight": { "stats": { "millisElapsed": 7.927667 } },
              "resultMaterialization": { "stats": { "millisElapsed": 2.300554 } },
              "metadata": { "lucene": { "totalSegments": 4, "totalDocs": 3000 } } } },
            "nReturned": 20, "executionTimeMillisEstimate": 0 },
          { "$_internalSearchIdLookup": { "limit": 20, "numDocsFilteredByIdLookup": 2 }, "executionTimeMillisEstimate": 1 },
          { "$limit": 20, "executionTimeMillisEstimate": 1 } ] }
        """;

    private const string Vector = """
        { "stages": [ { "$vectorSearch": { "index": "v", "explain": {
            "query": { "type": "WrappedKnnQuery", "stats": { "context": { "millisElapsed": 11.586706 } } },
            "metadata": { "lucene": { "totalSegments": 4, "totalDocs": 3000 } },
            "luceneVectorSegmentStats": [ { "id": "_3", "visitedDocCount": 107 }, { "id": "_2", "visitedDocCount": 67 } ] } },
            "executionTimeMillisEstimate": 39 } ] }
        """;

    [Fact]
    public void Text_search_shows_each_part_that_took_time()
    {
        var t = SearchTiming.Read(BsonDocument.Parse(Text));
        Assert.Equal(["Preparing and looking up", "Matching", "Collecting and sorting", "Highlighting", "Building results"], t.Phases.Select(p => p.Name));
        Assert.Equal(7.927667, t.Phases[3].Milliseconds);
        Assert.Equal(1.0, t.Phases[0].Milliseconds); // the clauses, which add up to more than their parent
        Assert.Equal(0.212035, t.Phases[1].Milliseconds);
        Assert.Equal((3000L, 4L, null, 2L), (t.IndexedDocuments, t.Segments, t.VectorsCompared, t.DroppedByLookup));
    }

    [Fact]
    public void Vector_search_counts_the_vectors_compared()
    {
        var t = SearchTiming.Read(BsonDocument.Parse(Vector));
        Assert.Equal(174, t.VectorsCompared);
        Assert.Equal(11.586706, Assert.Single(t.Phases).Milliseconds);
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("""{ "stages": [] }""")]
    [InlineData("""{ "stages": [ { "$search": 1 }, 5 ] }""")]
    public void An_unknown_layout_gives_empty_figures_rather_than_failing(string explain)
    {
        var t = SearchTiming.Read(BsonDocument.Parse(explain));
        Assert.Empty(t.Phases);
        Assert.Null(t.IndexedDocuments);
    }
}
