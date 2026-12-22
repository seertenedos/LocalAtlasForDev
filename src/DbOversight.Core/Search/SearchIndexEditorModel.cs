using DbOversight.Core.Models;

namespace DbOversight.Core.Search;

/// <summary>State behind the create and edit form. The page binds to it; the rules live here so they are tested.</summary>
public sealed class SearchIndexEditorModel
{
    private const string DefaultSearchName = "default";
    private const string DefaultVectorName = "vector_index";

    private SearchIndexEditorModel(bool isEdit) => IsEdit = isEdit;

    /// <summary>Editing keeps database, collection, name and type fixed: the server only updates the definition.</summary>
    public bool IsEdit { get; }
    public string Database { get; set; } = "";
    public string Collection { get; set; } = "";
    public string Name { get; set; } = DefaultSearchName;
    public SearchIndexType Type { get; private set; } = SearchIndexType.Search;
    public string DefinitionJson { get; set; } = "";
    public string? TemplateKey { get; private set; }

    public static SearchIndexEditorModel ForCreate(MongoNamespace? target = null)
    {
        var m = new SearchIndexEditorModel(isEdit: false)
        {
            Database = target?.Database ?? "",
            Collection = target?.Collection ?? "",
        };
        m.ApplyTemplate(SearchIndexTemplates.All[0].Key);
        return m;
    }

    public static SearchIndexEditorModel ForEdit(SearchIndexInfo index)
    {
        ArgumentNullException.ThrowIfNull(index);
        return new SearchIndexEditorModel(isEdit: true)
        {
            Database = index.Database,
            Collection = index.Collection,
            Name = index.Name,
            Type = index.Type,
            DefinitionJson = index.DefinitionJson,
        };
    }

    public void ApplyTemplate(string key)
    {
        var template = SearchIndexTemplates.All.FirstOrDefault(t => t.Key == key);
        if (template is null || IsEdit)
        {
            return;
        }
        if (Name is DefaultSearchName or DefaultVectorName or "")
        {
            Name = template.Type == SearchIndexType.VectorSearch ? DefaultVectorName : DefaultSearchName;
        }
        Type = template.Type;
        DefinitionJson = template.DefinitionJson;
        TemplateKey = key;
    }

    public SearchIndexDraft ToDraft() => new(Database, Collection, Name, Type, DefinitionJson);

    public ValidationResult Validate() => SearchIndexDefinitionValidator.Validate(ToDraft());
}
