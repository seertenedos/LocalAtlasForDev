using DbOversight.Core.Models;
using DbOversight.Core.Search;
using MongoDB.Bson;

namespace DbOversight.Core.Tests.Search;

public class SearchStageBuilderTests
{
    private static readonly SearchIndexInfo Text = new("shop", "products", "text", SearchIndexType.Search, SearchIndexStatus.Ready, true, "{}");
    private static readonly SearchIndexInfo Vector = Text with { Name = "vec", Type = SearchIndexType.VectorSearch };

    [Fact]
    public void Words_search_every_text_field_and_ask_for_highlights_counts_and_score_details()
    {
        var stage = SearchStageBuilder.FromForm("text", new SearchQueryInput { Text = " blue widget " }, []);
        Assert.Equal(BsonDocument.Parse("""
            { "index": "text", "text": { "query": "blue widget", "path": { "wildcard": "*" } },
              "highlight": { "path": { "wildcard": "*" } }, "count": { "type": "total" }, "scoreDetails": true }
            """), stage);
    }

    [Theory]
    [InlineData("name", """ "name" """)]
    [InlineData("name, details.colour ,", """ ["name", "details.colour"] """)]
    public void Named_fields_become_the_path(string fields, string expected)
    {
        var stage = SearchStageBuilder.FromForm("text", new SearchQueryInput { Text = "x", Fields = fields }, [])!;
        Assert.Equal(BsonDocument.Parse($"{{ v: {expected} }}")["v"], stage["text"]["path"]);
        Assert.Equal(stage["text"]["path"], stage["highlight"]["path"]);
    }

    [Theory]
    [InlineData(SearchMatch.Words, "text", true)]
    [InlineData(SearchMatch.Autocomplete, "autocomplete", true)]
    [InlineData(SearchMatch.Phrase, "phrase", false)] // phrase has no fuzzy option
    public void Match_picks_the_operator_and_fuzzy_applies_where_it_exists(SearchMatch match, string op, bool fuzzy)
    {
        var stage = SearchStageBuilder.FromForm("text", new SearchQueryInput { Text = "x", Fields = "name", Match = match, Fuzzy = true }, [])!;
        Assert.Equal(fuzzy, stage[op].AsBsonDocument.Contains("fuzzy"));
    }

    [Theory]
    [InlineData("", "name", SearchMatch.Words, "Type something")]
    [InlineData("x", "", SearchMatch.Autocomplete, "exactly one field")]
    [InlineData("x", "a,b", SearchMatch.Autocomplete, "exactly one field")]
    public void Incomplete_forms_are_explained(string text, string fields, SearchMatch match, string expected)
    {
        var errors = new List<string>();
        Assert.Null(SearchStageBuilder.FromForm("text", new SearchQueryInput { Text = text, Fields = fields, Match = match }, errors));
        Assert.Contains(expected, Assert.Single(errors));
    }

    [Theory]
    [InlineData("""{ "text": { "query": "a", "path": "b" } }""")]
    [InlineData("""{ "$search": { "text": { "query": "a", "path": "b" } } }""")]
    [InlineData("""{ $search: { index: "text", text: { query: "a", path: "b" } } }""")]
    public void Json_may_be_wrapped_and_gets_the_chosen_index(string json)
    {
        var stage = SearchStageBuilder.FromJson(Text, json, []);
        Assert.Equal(BsonDocument.Parse("""{ "index": "text", "text": { "query": "a", "path": "b" } }"""), stage);
    }

    [Theory]
    [InlineData("""[ { "$search": {} } ]""", "not the whole pipeline")]
    [InlineData("{ nope", "not valid JSON")]
    [InlineData("", "not valid JSON")]
    [InlineData("""{ "$vectorSearch": {} }""", "needs a $search stage")]
    [InlineData("""{ "$out": "x" }""", "needs a $search stage")]
    [InlineData("""{ "$search": 1 }""", "needs a $search stage")]
    [InlineData("""{ "index": "other", "text": {} }""", "'text' is selected")]
    public void Unusable_json_is_explained(string json, string expected)
    {
        var errors = new List<string>();
        Assert.Null(SearchStageBuilder.FromJson(Text, json, errors));
        Assert.Contains(expected, Assert.Single(errors));
    }

    [Fact]
    public void Vector_stage_keeps_the_vector_on_one_line_in_the_editor_and_survives_a_round_trip()
    {
        var stage = SearchStageBuilder.SimilarTo("vec", "embedding", new BsonArray { 0.1, 0.2, 0.3 }, 10);
        Assert.Equal(200, stage["numCandidates"].AsInt32);
        var json = JsonText.Format(stage);
        Assert.Contains("[0.1, 0.2, 0.3]", json);
        Assert.Contains("\n", json);
        Assert.Equal(stage, SearchStageBuilder.FromJson(Vector, json, []));
    }

    [Fact]
    public void An_id_is_tried_as_every_type_it_could_be()
    {
        const string hex = "6b29a8a92b0916d184071e8b";
        Assert.Empty(SearchStageBuilder.ParseIds("  "));
        Assert.Equal([new BsonString("sku-1")], SearchStageBuilder.ParseIds("sku-1"));
        Assert.Equal([new BsonString("42"), new BsonInt64(42)], SearchStageBuilder.ParseIds("42"));
        Assert.Contains(new BsonObjectId(ObjectId.Parse(hex)), SearchStageBuilder.ParseIds(hex));
        Assert.Contains(new BsonObjectId(ObjectId.Parse(hex)), SearchStageBuilder.ParseIds($"ObjectId('{hex}')"));
        Assert.Equal([new BsonObjectId(ObjectId.Parse(hex))], SearchStageBuilder.ParseIds($$"""{ "$oid": "{{hex}}" }"""));
        Assert.Equal([new BsonString("{oops")], SearchStageBuilder.ParseIds("{oops"));
        Assert.Contains(new BsonDouble(2.5), SearchStageBuilder.ParseIds("2.5"));
        Assert.Contains(new BsonDateTime(new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc)), SearchStageBuilder.ParseIds("2026-01-01T00:00:00Z"));
        var guid = Guid.NewGuid();
        Assert.Contains(new BsonBinaryData(guid, GuidRepresentation.Standard), SearchStageBuilder.ParseIds(guid.ToString()));
    }
}
