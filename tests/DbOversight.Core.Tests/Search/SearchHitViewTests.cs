using DbOversight.Core.Models;
using DbOversight.Core.Search;
using MongoDB.Bson;

namespace DbOversight.Core.Tests.Search;

public class SearchHitViewTests
{
    [Fact]
    public void Highlights_and_score_details_become_plain_lines()
    {
        var hit = new SearchHit(
            BsonDocument.Parse("""{ "_id": { "$oid": "6b29a8a92b0916d184071e8b" }, "desc": "red gadget" }"""), 0.43,
            new BsonArray { BsonDocument.Parse("""{ "path": "desc", "texts": [ { "value": "red ", "type": "text" }, { "value": "gadget", "type": "hit" } ] }"""),
                BsonDocument.Parse("""{ "path": { "value": "title", "multi": "en" }, "texts": [] }"""), "odd" },
            BsonDocument.Parse("""
                { "value": 0.43, "description": "sum of:", "details": [
                  { "value": 0.43, "description": "$type:string/desc:gadget [BM25Similarity], result of:", "details": [] } ] }
                """));

        var view = SearchHitView.From(hit, 1);

        Assert.Equal("6b29a8a92b0916d184071e8b", view.Id);
        Assert.Equal([new HighlightPart("red ", false), new HighlightPart("gadget", true)], view.Highlights[0].Parts);
        Assert.Equal("title", view.Highlights[1].Path);
        Assert.Equal([new ScoreLine(0, 0.43, "sum of"), new ScoreLine(1, 0.43, "desc:gadget [BM25Similarity], result of")], view.ScoreLines);
    }

    [Fact]
    public void A_hit_without_id_highlights_or_details_still_shows()
    {
        var view = SearchHitView.From(new SearchHit(new BsonDocument("a", 1), null), 3);
        Assert.Equal("(no _id)", view.Id);
        Assert.Empty(view.Highlights);
        Assert.Empty(view.ScoreLines);
    }

    [Fact]
    public void Ids_that_are_not_text_show_as_json()
    {
        Assert.Equal("sku", SearchHitView.IdText("sku"));
        Assert.Equal("7", SearchHitView.IdText(7));
        Assert.Contains("\"a\"", SearchHitView.IdText(new BsonDocument("a", 1)));
    }

    [Fact]
    public void Long_values_are_replaced_by_their_size()
    {
        var doc = new BsonDocument
        {
            { "vector", new BsonArray(Enumerable.Repeat(0.5, 1536)) },
            { "nested", new BsonDocument("text", new string('x', 600)) },
            { "tags", new BsonArray(Enumerable.Repeat("t", 25)) },
            { "bin", new BsonBinaryData(new byte[100]) },
            { "small", new BsonArray { 1, 2 } },
        };
        var s = SearchHitView.Shorten(doc);
        Assert.Equal("[1536 numbers]", s["vector"]);
        Assert.EndsWith("… (600 characters)", s["nested"]["text"].AsString);
        Assert.Equal("… 5 more", s["tags"].AsBsonArray[^1]);
        Assert.Equal("[100 bytes]", s["bin"]);
        Assert.Equal(doc["small"], s["small"]);
        Assert.Equal(1536, doc["vector"].AsBsonArray.Count);
    }
}
