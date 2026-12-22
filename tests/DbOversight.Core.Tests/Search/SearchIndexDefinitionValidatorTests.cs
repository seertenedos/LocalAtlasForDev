using DbOversight.Core.Models;
using DbOversight.Core.Search;

namespace DbOversight.Core.Tests.Search;

public class SearchIndexDefinitionValidatorTests
{
    private static SearchIndexDraft Search(string json, string name = "default") =>
        new("app", "items", name, SearchIndexType.Search, json);

    private static SearchIndexDraft Vector(string json, string name = "vec") =>
        new("app", "items", name, SearchIndexType.VectorSearch, json);

    private static void AssertError(ValidationResult r, string fragment)
    {
        Assert.False(r.IsValid);
        Assert.Contains(r.Errors, e => e.Contains(fragment, StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void Dynamic_search_mapping_is_valid()
    {
        var r = SearchIndexDefinitionValidator.Validate(Search("""{ "mappings": { "dynamic": true } }"""));
        Assert.True(r.IsValid, string.Join("; ", r.Errors));
        Assert.Empty(r.Warnings);
    }

    [Fact]
    public void Static_mapping_with_fields_and_options_is_valid()
    {
        const string json = """
            {
              "analyzer": "lucene.standard",
              "storedSource": true,
              "mappings": {
                "dynamic": false,
                "fields": {
                  "title": [{ "type": "string" }, { "type": "autocomplete" }],
                  "price": { "type": "number" },
                  "tags": { "type": "token" }
                }
              }
            }
            """;
        var r = SearchIndexDefinitionValidator.Validate(Search(json));
        Assert.True(r.IsValid, string.Join("; ", r.Errors));
        Assert.Empty(r.Warnings);
    }

    [Fact]
    public void Dynamic_type_set_object_is_accepted()
    {
        var r = SearchIndexDefinitionValidator.Validate(Search("""{ "mappings": { "dynamic": { "typeSet": "t" } }, "typeSets": [] }"""));
        Assert.True(r.IsValid, string.Join("; ", r.Errors));
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void Name_is_required(string name) =>
        AssertError(SearchIndexDefinitionValidator.Validate(Search("""{ "mappings": { "dynamic": true } }""", name)), "name");

    [Fact]
    public void Name_with_surrounding_spaces_is_rejected() =>
        AssertError(SearchIndexDefinitionValidator.Validate(Search("""{ "mappings": { "dynamic": true } }""", " x ")), "space");

    [Fact]
    public void Database_and_collection_are_required()
    {
        var r = SearchIndexDefinitionValidator.Validate(new SearchIndexDraft(" ", "", "n", SearchIndexType.Search, """{ "mappings": { "dynamic": true } }"""));
        AssertError(r, "database");
        AssertError(r, "collection");
    }

    [Theory]
    [InlineData("admin")]
    [InlineData("local")]
    [InlineData("config")]
    public void System_databases_are_rejected(string db) =>
        AssertError(SearchIndexDefinitionValidator.Validate(new SearchIndexDraft(db, "c", "n", SearchIndexType.Search, """{ "mappings": { "dynamic": true } }""")), "system");

    [Fact]
    public void System_collections_are_rejected() =>
        AssertError(SearchIndexDefinitionValidator.Validate(new SearchIndexDraft("app", "system.profile", "n", SearchIndexType.Search, """{ "mappings": { "dynamic": true } }""")), "system");

    [Fact]
    public void Invalid_json_reports_the_line()
    {
        var r = SearchIndexDefinitionValidator.Validate(Search("{\n  \"mappings\": {\n    \"dynamic\": true,\n  }\n"));
        AssertError(r, "line");
    }

    [Theory]
    [InlineData("[]")]
    [InlineData("42")]
    [InlineData("")]
    public void Definition_must_be_a_json_object(string json) =>
        AssertError(SearchIndexDefinitionValidator.Validate(Search(json)), "object");

    [Fact]
    public void Search_needs_mappings() =>
        AssertError(SearchIndexDefinitionValidator.Validate(Search("""{ "analyzer": "lucene.standard" }""")), "mappings");

    [Fact]
    public void Search_mappings_must_be_an_object() =>
        AssertError(SearchIndexDefinitionValidator.Validate(Search("""{ "mappings": true }""")), "mappings");

    [Theory]
    [InlineData("""{ "mappings": { "dynamic": false } }""")]
    [InlineData("""{ "mappings": { } }""")]
    public void Static_mapping_without_fields_is_a_warning_because_mongot_accepts_it(string json)
    {
        // mongot defaults dynamic to false and fields to {} (DocumentFieldDefinition), so this is legal but indexes nothing.
        var r = SearchIndexDefinitionValidator.Validate(Search(json));
        Assert.True(r.IsValid, string.Join("; ", r.Errors));
        Assert.Contains(r.Warnings, w => w.Contains("fields"));
    }

    [Fact]
    public void Dynamic_must_be_boolean_or_object() =>
        AssertError(SearchIndexDefinitionValidator.Validate(Search("""{ "mappings": { "dynamic": "yes" } }""")), "dynamic");

    [Fact]
    public void Field_without_type_is_rejected() =>
        AssertError(SearchIndexDefinitionValidator.Validate(Search("""{ "mappings": { "fields": { "title": { "analyzer": "x" } } } }""")), "title");

    [Fact]
    public void Field_mapping_must_be_object_or_array_of_objects() =>
        AssertError(SearchIndexDefinitionValidator.Validate(Search("""{ "mappings": { "fields": { "title": "string" } } }""")), "title");

    [Fact]
    public void Nested_document_fields_are_checked()
    {
        const string json = """{ "mappings": { "fields": { "address": { "type": "document", "fields": { "city": { } } } } } }""";
        AssertError(SearchIndexDefinitionValidator.Validate(Search(json)), "address.city");
    }

    [Fact]
    public void Unknown_field_type_is_a_warning_not_an_error()
    {
        var r = SearchIndexDefinitionValidator.Validate(Search("""{ "mappings": { "fields": { "title": { "type": "hologram" } } } }"""));
        Assert.True(r.IsValid);
        Assert.Contains(r.Warnings, w => w.Contains("hologram"));
    }

    [Fact]
    public void Unknown_top_level_option_is_a_warning()
    {
        var r = SearchIndexDefinitionValidator.Validate(Search("""{ "mappings": { "dynamic": true }, "mapings": {} }"""));
        Assert.True(r.IsValid);
        Assert.Contains(r.Warnings, w => w.Contains("mapings"));
    }

    [Fact]
    public void Vector_definition_is_valid()
    {
        const string json = """
            { "fields": [
                { "type": "vector", "path": "embedding", "numDimensions": 1536, "similarity": "cosine", "quantization": "scalar" },
                { "type": "filter", "path": "category" }
            ] }
            """;
        var r = SearchIndexDefinitionValidator.Validate(Vector(json));
        Assert.True(r.IsValid, string.Join("; ", r.Errors));
        Assert.Empty(r.Warnings);
    }

    [Fact]
    public void Vector_needs_a_fields_array() =>
        AssertError(SearchIndexDefinitionValidator.Validate(Vector("""{ "mappings": { "dynamic": true } }""")), "fields");

    [Fact]
    public void Vector_without_a_vector_field_is_a_warning()
    {
        var r = SearchIndexDefinitionValidator.Validate(Vector("""{ "fields": [ { "type": "filter", "path": "a" } ] }"""));
        Assert.True(r.IsValid, string.Join("; ", r.Errors));
        Assert.Contains(r.Warnings, w => w.Contains("vector"));
    }

    [Theory]
    [InlineData("text")]
    [InlineData("autoEmbed")]
    public void Text_and_auto_embed_fields_count_as_embedding_fields(string type)
    {
        var r = SearchIndexDefinitionValidator.Validate(Vector($$"""{ "fields": [ { "type": "{{type}}", "path": "body" } ] }"""));
        Assert.True(r.IsValid, string.Join("; ", r.Errors));
        Assert.Empty(r.Warnings);
    }

    [Fact]
    public void Embedded_documents_vector_field_is_accepted()
    {
        var r = SearchIndexDefinitionValidator.Validate(Vector("""{ "fields": [ { "type": "vector", "path": "v", "numDimensions": 3, "similarity": "cosine" }, { "type": "embeddedDocuments", "path": "parts" } ] }"""));
        Assert.True(r.IsValid, string.Join("; ", r.Errors));
        Assert.Empty(r.Warnings);
    }

    [Fact]
    public void Known_vector_top_level_options_raise_no_warning()
    {
        var r = SearchIndexDefinitionValidator.Validate(Vector("""{ "numPartitions": 1, "storedSource": true, "fields": [ { "type": "vector", "path": "v", "numDimensions": 3, "similarity": "cosine" } ] }"""));
        Assert.Empty(r.Warnings);
    }

    [Fact]
    public void Vector_field_needs_path_dimensions_and_similarity()
    {
        var r = SearchIndexDefinitionValidator.Validate(Vector("""{ "fields": [ { "type": "vector" } ] }"""));
        AssertError(r, "path");
        AssertError(r, "numDimensions");
        AssertError(r, "similarity");
    }

    [Theory]
    [InlineData("0")]
    [InlineData("8193")]
    [InlineData("1.5")]
    [InlineData("\"3\"")]
    public void Vector_dimensions_must_be_a_whole_number_from_1_to_8192(string dims) =>
        AssertError(SearchIndexDefinitionValidator.Validate(Vector($$"""{ "fields": [ { "type": "vector", "path": "v", "numDimensions": {{dims}}, "similarity": "cosine" } ] }""")), "numDimensions");

    [Fact]
    public void Vector_similarity_must_be_a_known_function() =>
        AssertError(SearchIndexDefinitionValidator.Validate(Vector("""{ "fields": [ { "type": "vector", "path": "v", "numDimensions": 3, "similarity": "manhattan" } ] }""")), "similarity");

    [Fact]
    public void Vector_quantization_must_be_known() =>
        AssertError(SearchIndexDefinitionValidator.Validate(Vector("""{ "fields": [ { "type": "vector", "path": "v", "numDimensions": 3, "similarity": "cosine", "quantization": "tiny" } ] }""")), "quantization");

    [Fact]
    public void Unknown_vector_field_type_is_a_warning()
    {
        var r = SearchIndexDefinitionValidator.Validate(Vector("""{ "fields": [ { "type": "vector", "path": "v", "numDimensions": 3, "similarity": "cosine" }, { "type": "string", "path": "x" } ] }"""));
        Assert.True(r.IsValid, string.Join("; ", r.Errors));
        Assert.Contains(r.Warnings, w => w.Contains("string"));
    }

    [Fact]
    public void Vector_field_without_a_type_is_an_error() =>
        AssertError(SearchIndexDefinitionValidator.Validate(Vector("""{ "fields": [ { "path": "x" } ] }""")), "type");

    [Fact]
    public void Vector_field_entries_must_be_objects() =>
        AssertError(SearchIndexDefinitionValidator.Validate(Vector("""{ "fields": [ "v" ] }""")), "fields[0]");

    [Fact]
    public void Filter_needs_a_path() =>
        AssertError(SearchIndexDefinitionValidator.Validate(Vector("""{ "fields": [ { "type": "vector", "path": "v", "numDimensions": 3, "similarity": "cosine" }, { "type": "filter" } ] }""")), "fields[1]");

    [Fact]
    public void Templates_all_pass_validation()
    {
        foreach (var t in SearchIndexTemplates.All)
        {
            var r = SearchIndexDefinitionValidator.Validate(new SearchIndexDraft("app", "items", "n", t.Type, t.DefinitionJson));
            Assert.True(r.IsValid, $"{t.Key}: {string.Join("; ", r.Errors)}");
            Assert.Empty(r.Warnings);
        }
    }

    [Fact]
    public void Templates_have_unique_keys_and_cover_both_types()
    {
        Assert.Equal(SearchIndexTemplates.All.Count, SearchIndexTemplates.All.Select(t => t.Key).Distinct().Count());
        Assert.Contains(SearchIndexTemplates.All, t => t.Type == SearchIndexType.Search);
        Assert.Contains(SearchIndexTemplates.All, t => t.Type == SearchIndexType.VectorSearch);
    }
}
