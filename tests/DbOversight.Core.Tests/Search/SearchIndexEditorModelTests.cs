using DbOversight.Core.Models;
using DbOversight.Core.Search;

namespace DbOversight.Core.Tests.Search;

public class SearchIndexEditorModelTests
{
    [Fact]
    public void New_editor_starts_from_the_dynamic_template_with_a_default_name()
    {
        var m = SearchIndexEditorModel.ForCreate();
        Assert.False(m.IsEdit);
        Assert.Equal("default", m.Name);
        Assert.Equal(SearchIndexType.Search, m.Type);
        Assert.Equal(SearchIndexTemplates.All[0].DefinitionJson, m.DefinitionJson);
        Assert.Equal("dynamic", m.TemplateKey);
    }

    [Fact]
    public void New_editor_can_be_prefilled_with_a_namespace()
    {
        var m = SearchIndexEditorModel.ForCreate(new MongoNamespace("app", "items"));
        Assert.Equal("app", m.Database);
        Assert.Equal("items", m.Collection);
    }

    [Fact]
    public void Applying_a_template_sets_type_and_definition_and_a_matching_name()
    {
        var m = SearchIndexEditorModel.ForCreate();
        m.ApplyTemplate("vector");
        Assert.Equal(SearchIndexType.VectorSearch, m.Type);
        Assert.Contains("numDimensions", m.DefinitionJson);
        Assert.Equal("vector_index", m.Name);

        m.ApplyTemplate("static");
        Assert.Equal(SearchIndexType.Search, m.Type);
        Assert.Equal("default", m.Name);
    }

    [Fact]
    public void A_name_the_user_typed_is_kept_when_switching_templates()
    {
        var m = SearchIndexEditorModel.ForCreate();
        m.Name = "products_search";
        m.ApplyTemplate("vector");
        Assert.Equal("products_search", m.Name);
    }

    [Fact]
    public void Unknown_template_key_changes_nothing()
    {
        var m = SearchIndexEditorModel.ForCreate();
        var before = m.DefinitionJson;
        m.ApplyTemplate("nope");
        Assert.Equal(before, m.DefinitionJson);
        Assert.Equal("dynamic", m.TemplateKey);
    }

    [Fact]
    public void Edit_editor_copies_the_index_and_locks_identity()
    {
        var info = new SearchIndexInfo("app", "items", "vec", SearchIndexType.VectorSearch, SearchIndexStatus.Ready, true, "{ \"fields\": [] }", "id1");
        var m = SearchIndexEditorModel.ForEdit(info);
        Assert.True(m.IsEdit);
        Assert.Equal(("app", "items", "vec", SearchIndexType.VectorSearch), (m.Database, m.Collection, m.Name, m.Type));
        Assert.Equal(info.DefinitionJson, m.DefinitionJson);
        Assert.Null(m.TemplateKey);
    }

    [Fact]
    public void Validation_reflects_the_current_text()
    {
        var m = SearchIndexEditorModel.ForCreate(new MongoNamespace("app", "items"));
        Assert.True(m.Validate().IsValid);
        m.DefinitionJson = "{";
        Assert.False(m.Validate().IsValid);
    }

    [Fact]
    public void Draft_carries_every_field()
    {
        var m = SearchIndexEditorModel.ForCreate(new MongoNamespace("app", "items"));
        Assert.Equal(new SearchIndexDraft("app", "items", "default", SearchIndexType.Search, m.DefinitionJson), m.ToDraft());
    }
}
