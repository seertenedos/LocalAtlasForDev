using DbOversight.Core.Models;
using DbOversight.Core.Search;

namespace DbOversight.Core.Tests.Search;

public class SearchIndexFieldsTests
{
    private static SearchIndexFields Read(string definition, SearchIndexType type = SearchIndexType.Search) =>
        SearchIndexFields.Read(new("d", "c", "i", type, SearchIndexStatus.Ready, true, definition));

    [Fact]
    public void Text_and_autocomplete_fields_are_found_including_nested_ones()
    {
        var f = Read("""
            { "mappings": { "dynamic": false, "fields": {
                "title": [ { "type": "string" }, { "type": "autocomplete" } ],
                "price": { "type": "number" },
                "maker": { "type": "document", "fields": { "name": { "type": "string" } } } } } }
            """);
        Assert.False(f.Dynamic);
        Assert.Equal(["title", "maker.name"], f.Text);
        Assert.Equal(["title"], f.Autocomplete);
    }

    [Theory]
    [InlineData("""{ "mappings": { "dynamic": true } }""", true)]
    [InlineData("""{ "mappings": { "dynamic": { "typeSet": "x" } } }""", true)]
    [InlineData("""{ "mappings": { "fields": { "a": { "type": "document", "dynamic": true } } } }""", true)]
    [InlineData("""{ "mappings": 1 }""", false)]
    [InlineData("{}", false)]
    [InlineData("not json", false)]
    public void Dynamic_is_true_when_any_level_maps_fields_by_itself(string definition, bool expected) =>
        Assert.Equal(expected, Read(definition).Dynamic);

    [Fact]
    public void Dimensions_come_from_the_named_vector_field()
    {
        var index = new SearchIndexInfo("d", "c", "i", SearchIndexType.VectorSearch, SearchIndexStatus.Ready, true,
            """{ "fields": [ { "type": "vector", "path": "a", "numDimensions": 3 }, { "type": "vector", "path": "b", "numDimensions": 4 } ] }""");
        Assert.Equal(4, SearchIndexFields.Dimensions(index, "b"));
        Assert.Null(SearchIndexFields.Dimensions(index, "c"));
        Assert.Null(SearchIndexFields.Dimensions(index with { DefinitionJson = "x" }, "a"));
    }

    [Fact]
    public void Vector_indexes_list_their_vector_fields() =>
        Assert.Equal(["emb"], Read("""{ "fields": [ { "type": "filter", "path": "cat" }, { "type": "vector", "path": "emb" } ] }""",
            SearchIndexType.VectorSearch).Vectors);
}
