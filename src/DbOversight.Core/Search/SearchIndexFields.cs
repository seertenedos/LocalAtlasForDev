using DbOversight.Core.Models;
using MongoDB.Bson;

namespace DbOversight.Core.Search;

/// <summary>
/// The fields an index definition names, by what they can be searched for. Text and Autocomplete are for
/// search indexes, Vectors for vector indexes. Dynamic means unnamed text fields are indexed too.
/// </summary>
public sealed record SearchIndexFields(
    bool Dynamic, IReadOnlyList<string> Text, IReadOnlyList<string> Autocomplete, IReadOnlyList<string> Vectors)
{
    private static readonly SearchIndexFields None = new(false, [], [], []);

    /// <summary>How many numbers a vector field holds, or null when the index does not say.</summary>
    public static int? Dimensions(SearchIndexInfo index, string path)
    {
        ArgumentNullException.ThrowIfNull(index);
        var fields = SearchIndexDefinitionValidator.Parse(index.DefinitionJson, [])?.GetValue("fields", BsonNull.Value) ?? BsonNull.Value;
        return Documents(fields)
            .Where(f => f.GetValue("path", BsonNull.Value) == path && f.TryGetValue("numDimensions", out var n) && n.IsNumeric)
            .Select(f => (int?)f["numDimensions"].ToInt32())
            .FirstOrDefault();
    }

    public static SearchIndexFields Read(SearchIndexInfo index)
    {
        ArgumentNullException.ThrowIfNull(index);
        if (SearchIndexDefinitionValidator.Parse(index.DefinitionJson, []) is not { } definition)
        {
            return None;
        }
        if (index.Type == SearchIndexType.VectorSearch)
        {
            var vectors = Documents(definition.GetValue("fields", BsonNull.Value))
                .Where(f => TypeOf(f) == "vector" && f.TryGetValue("path", out var p) && p.IsString)
                .Select(f => f["path"].AsString);
            return None with { Vectors = vectors.ToList() };
        }
        if (!definition.TryGetValue("mappings", out var mappings) || !mappings.IsBsonDocument)
        {
            return None;
        }
        var text = new List<string>();
        var autocomplete = new List<string>();
        var dynamic = Walk(mappings.AsBsonDocument, "", text, autocomplete);
        return new SearchIndexFields(dynamic, text, autocomplete, []);
    }

    /// <summary>Returns whether this level, or any below it, maps fields dynamically.</summary>
    private static bool Walk(BsonDocument mapping, string prefix, List<string> text, List<string> autocomplete)
    {
        var dynamic = mapping.TryGetValue("dynamic", out var d) && (d.IsBsonDocument || (d.IsBoolean && d.AsBoolean));
        if (!mapping.TryGetValue("fields", out var fields) || !fields.IsBsonDocument)
        {
            return dynamic;
        }
        foreach (var field in fields.AsBsonDocument)
        {
            var path = prefix + field.Name;
            foreach (var type in Documents(field.Value))
            {
                switch (TypeOf(type))
                {
                    case "string":
                        text.Add(path);
                        break;
                    case "autocomplete":
                        autocomplete.Add(path);
                        break;
                    case "document": // embeddedDocuments need their own operator, so they are left out
                        dynamic |= Walk(type, path + ".", text, autocomplete);
                        break;
                }
            }
        }
        return dynamic;
    }

    /// <summary>A field maps to one definition or to a list of them.</summary>
    private static IEnumerable<BsonDocument> Documents(BsonValue value) =>
        value.IsBsonDocument ? [value.AsBsonDocument]
        : value.IsBsonArray ? value.AsBsonArray.Where(v => v.IsBsonDocument).Select(v => v.AsBsonDocument)
        : [];

    private static string? TypeOf(BsonDocument field) => field.TryGetValue("type", out var t) && t.IsString ? t.AsString : null;
}
