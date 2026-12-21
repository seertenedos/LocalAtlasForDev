using LocalAtlas.Core.Search;
using MongoDB.Bson;

namespace LocalAtlas.Core.Tests.Search;

public class SearchTimingTests
{
    // Both trimmed from real explain output: mongod 9.0.9, mongot 1.80.0.
    private const string Text = """
        { "stages": [
          { "$_internalSearchMongotRemote": { "explain": {
              "query": { "type": "BooleanQuery", "stats": { "context": { "millisElapsed": 0.863071 }, "match": { "millisElapsed": 0 }, "score": { "millisElapsed": 0 } } },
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
        Assert.Equal(["Preparing and looking up", "Collecting and sorting", "Highlighting", "Building results"], t.Phases.Select(p => p.Name));
        Assert.Equal(7.927667, t.Phases[2].Milliseconds);
        Assert.Equal((1d, 3000L, 4L, null, 2L), (t.TotalMilliseconds, t.IndexedDocuments, t.Segments, t.VectorsCompared, t.DroppedByLookup));
    }

    [Fact]
    public void Vector_search_counts_the_vectors_compared()
    {
        var t = SearchTiming.Read(BsonDocument.Parse(Vector));
        Assert.Equal(174, t.VectorsCompared);
        Assert.Equal(39, t.TotalMilliseconds);
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("""{ "stages": [] }""")]
    [InlineData("""{ "stages": [ { "$search": 1 }, 5 ] }""")]
    public void An_unknown_layout_gives_empty_figures_rather_than_failing(string explain)
    {
        var t = SearchTiming.Read(BsonDocument.Parse(explain));
        Assert.Empty(t.Phases);
        Assert.Null(t.TotalMilliseconds);
        Assert.Null(t.IndexedDocuments);
    }
}
