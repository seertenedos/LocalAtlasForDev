using DbOversight.Core.Search;
using MongoDB.Bson;

namespace DbOversight.Core.Tests.Search;

public class JsonTextTests
{
    [Fact]
    public void Json_is_indented_with_simple_arrays_on_one_line_and_short_numbers()
    {
        var doc = new BsonDocument
        {
            { "a \"b\"", 0.1 }, { "v", new BsonArray { 1.0, 2, "x" } }, { "empty", new BsonDocument() },
            { "list", new BsonArray { new BsonDocument("n", BsonNull.Value) } },
        };
        Assert.Equal("""
            {
              "a \"b\"": 0.1,
              "v": [1.0, 2, "x"],
              "empty": { },
              "list": [
                {
                  "n": null
                }
              ]
            }
            """.ReplaceLineEndings("\n"), JsonText.Format(doc));
    }

    [Fact]
    public void Every_kind_of_value_reads_back_unchanged()
    {
        var doc = new BsonDocument
        {
            { "id", ObjectId.GenerateNewId() }, { "date", new BsonDateTime(1_800_000_000_123) }, { "long", 9_007_199_254_740_993 },
            { "dec", new BsonDecimal128(1.10m) }, { "bin", new BsonBinaryData(new byte[] { 1, 2 }) }, { "inf", double.PositiveInfinity },
            { "tiny", 1e-300 }, { "big", 1e21 }, { "vector", new BsonArray { 0.1, -1.0, 1d / 3 } },
        };
        Assert.Equal(doc, BsonDocument.Parse(JsonText.Format(doc)));
    }
}
