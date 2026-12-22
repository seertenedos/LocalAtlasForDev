using System.Text.Json;
using DbOversight.Core.Models;
using MongoDB.Bson;

namespace DbOversight.Core.Search;

/// <summary>
/// Catches the common mistakes before a definition reaches mongot, with messages that name the field.
/// It is deliberately incomplete: anything it does not recognise is a warning, and mongot has the final say.
/// Accepts strict JSON and the relaxed shell syntax (unquoted keys) that mongosh users paste.
/// </summary>
public static class SearchIndexDefinitionValidator
{
    private static readonly HashSet<string> SystemDatabases = new(StringComparer.Ordinal) { "admin", "local", "config" };

    private static readonly HashSet<string> SearchOptions = new(StringComparer.Ordinal)
    {
        "analyzer", "analyzers", "mappings", "numPartitions", "searchAnalyzer", "sort", "storedSource", "synonyms", "typeSets",
    };

    private static readonly HashSet<string> SearchFieldTypes = new(StringComparer.Ordinal)
    {
        "autocomplete", "boolean", "date", "dateFacet", "document", "embeddedDocuments", "geo", "knnVector", "number",
        "numberFacet", "objectId", "string", "stringFacet", "token", "uuid", "vector", "autoEmbed",
    };

    private static readonly HashSet<string> VectorOptions = new(StringComparer.Ordinal)
    {
        "fields", "numPartitions", "storedSource", "nestedRoot", "indexNamespace",
    };

    private static readonly HashSet<string> Similarities = new(StringComparer.Ordinal) { "euclidean", "cosine", "dotProduct" };
    private static readonly HashSet<string> Quantizations = new(StringComparer.Ordinal) { "none", "scalar", "binary" };
    public const int MaxVectorDimensions = 8192;

    public static ValidationResult Validate(SearchIndexDraft draft)
    {
        ArgumentNullException.ThrowIfNull(draft);
        var errors = new List<string>();
        var warnings = new List<string>();

        ValidateTarget(draft, errors);

        var definition = Parse(draft.DefinitionJson, errors);
        if (definition is not null)
        {
            if (draft.Type == SearchIndexType.VectorSearch)
            {
                ValidateVector(definition, errors, warnings);
            }
            else
            {
                ValidateSearch(definition, errors, warnings);
            }
        }
        return new ValidationResult(errors, warnings);
    }

    /// <summary>Parses a definition, or returns null and adds an error that points at the problem.</summary>
    public static BsonDocument? Parse(string? json, List<string> errors)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            errors.Add("The definition must be a JSON object, for example { \"mappings\": { \"dynamic\": true } }.");
            return null;
        }
        try
        {
            return BsonDocument.Parse(json);
        }
        catch (Exception bsonError) when (bsonError is FormatException or InvalidOperationException or ArgumentException)
        {
            var trimmed = json.TrimStart();
            if (trimmed.Length > 0 && trimmed[0] != '{')
            {
                errors.Add("The definition must be a JSON object that starts with {.");
                return null;
            }
            errors.Add(DescribeSyntaxError(json, bsonError));
            return null;
        }
    }

    private static string DescribeSyntaxError(string json, Exception bsonError)
    {
        try
        {
            using var _ = JsonDocument.Parse(json);
        }
        catch (JsonException e) when (e.LineNumber is not null)
        {
            return $"The definition is not valid JSON near line {e.LineNumber + 1}, column {e.BytePositionInLine + 1}.";
        }
        return $"The definition is not valid JSON: {bsonError.Message}";
    }

    private static void ValidateTarget(SearchIndexDraft draft, List<string> errors)
    {
        if (string.IsNullOrWhiteSpace(draft.Name))
        {
            errors.Add("An index name is required.");
        }
        else if (draft.Name.Trim() != draft.Name)
        {
            errors.Add("The index name must not start or end with a space.");
        }

        var db = draft.Database?.Trim() ?? "";
        var coll = draft.Collection?.Trim() ?? "";
        if (db.Length == 0)
        {
            errors.Add("A database is required.");
        }
        else if (SystemDatabases.Contains(db))
        {
            errors.Add($"Search indexes cannot be created in the system database '{db}'.");
        }
        if (coll.Length == 0)
        {
            errors.Add("A collection is required.");
        }
        else if (coll.StartsWith("system.", StringComparison.Ordinal))
        {
            errors.Add($"Search indexes cannot be created on the system collection '{coll}'.");
        }
    }

    private static void ValidateSearch(BsonDocument definition, List<string> errors, List<string> warnings)
    {
        foreach (var name in definition.Names.Where(n => !SearchOptions.Contains(n)))
        {
            warnings.Add($"'{name}' is not a search index option this app knows. Check the spelling; mongot will reject it if it is wrong.");
        }

        if (!definition.TryGetValue("mappings", out var mappings))
        {
            errors.Add("A search index needs \"mappings\", for example \"mappings\": { \"dynamic\": true }.");
            return;
        }
        if (!mappings.IsBsonDocument)
        {
            errors.Add("\"mappings\" must be an object.");
            return;
        }
        ValidateMapping(mappings.AsBsonDocument, "mappings", isRoot: true, errors, warnings);
    }

    private static void ValidateMapping(BsonDocument mapping, string where, bool isRoot, List<string> errors, List<string> warnings)
    {
        var dynamic = false;
        if (mapping.TryGetValue("dynamic", out var d))
        {
            if (d.IsBoolean)
            {
                dynamic = d.AsBoolean;
            }
            else if (d.IsBsonDocument)
            {
                dynamic = true; // { "typeSet": "..." }
            }
            else
            {
                errors.Add($"\"{where}.dynamic\" must be true, false or an object naming a typeSet.");
                return;
            }
        }

        var hasFields = mapping.TryGetValue("fields", out var fields);
        if (hasFields && !fields!.IsBsonDocument)
        {
            errors.Add($"\"{where}.fields\" must be an object keyed by field name.");
            return;
        }

        if (isRoot && !dynamic && (!hasFields || fields!.AsBsonDocument.ElementCount == 0))
        {
            // mongot accepts this (dynamic defaults to false, fields to {}), but the index will hold nothing.
            warnings.Add("With \"dynamic\" false or missing and no \"mappings.fields\", the index holds no fields and every search returns nothing.");
            return;
        }

        if (!hasFields)
        {
            return;
        }
        foreach (var field in fields!.AsBsonDocument)
        {
            var path = isRoot ? field.Name : $"{where}.{field.Name}";
            if (field.Value.IsBsonDocument)
            {
                ValidateFieldMapping(field.Value.AsBsonDocument, path, errors, warnings);
            }
            else if (field.Value.IsBsonArray && field.Value.AsBsonArray.Count > 0 && field.Value.AsBsonArray.All(v => v.IsBsonDocument))
            {
                foreach (var item in field.Value.AsBsonArray)
                {
                    ValidateFieldMapping(item.AsBsonDocument, path, errors, warnings);
                }
            }
            else
            {
                errors.Add($"Field '{path}' must be an object such as {{ \"type\": \"string\" }}, or an array of them.");
            }
        }
    }

    private static void ValidateFieldMapping(BsonDocument field, string path, List<string> errors, List<string> warnings)
    {
        if (!field.TryGetValue("type", out var type) || !type.IsString)
        {
            errors.Add($"Field '{path}' needs a \"type\", such as \"string\", \"number\" or \"token\".");
            return;
        }
        var t = type.AsString;
        if (!SearchFieldTypes.Contains(t))
        {
            warnings.Add($"Field '{path}' has type '{t}', which this app does not recognise.");
        }
        if (t is "document" or "embeddedDocuments")
        {
            ValidateMapping(field, path, isRoot: false, errors, warnings);
        }
    }

    private static void ValidateVector(BsonDocument definition, List<string> errors, List<string> warnings)
    {
        foreach (var name in definition.Names.Where(n => !VectorOptions.Contains(n)))
        {
            warnings.Add($"'{name}' is not a vector search index option this app knows.");
        }
        if (!definition.TryGetValue("fields", out var fields) || !fields.IsBsonArray || fields.AsBsonArray.Count == 0)
        {
            errors.Add("A vector search index needs a \"fields\" array with at least one { \"type\": \"vector\" } entry.");
            return;
        }

        var vectorCount = 0;
        var items = fields.AsBsonArray;
        for (var i = 0; i < items.Count; i++)
        {
            var where = $"fields[{i}]";
            if (!items[i].IsBsonDocument)
            {
                errors.Add($"{where} must be an object.");
                continue;
            }
            var field = items[i].AsBsonDocument;
            var type = field.TryGetValue("type", out var tv) && tv.IsString ? tv.AsString : null;
            if (type is null)
            {
                errors.Add($"{where} needs a \"type\", such as \"vector\" or \"filter\".");
                continue;
            }
            if (!field.TryGetValue("path", out var path) || !path.IsString || string.IsNullOrWhiteSpace(path.AsString))
            {
                errors.Add($"{where} needs a \"path\" naming the document field.");
            }
            switch (type)
            {
                case "vector":
                    vectorCount++;
                    ValidateVectorField(field, where, errors);
                    break;
                case "autoEmbed" or "text":
                    vectorCount++; // mongot generates the embeddings
                    break;
                case "filter" or "embeddedDocuments":
                    break;
                default:
                    warnings.Add($"{where} has type '{type}', which this app does not recognise. Known types: vector, filter, text, autoEmbed, embeddedDocuments.");
                    break;
            }
        }
        if (vectorCount == 0)
        {
            warnings.Add("There is no \"vector\" (or \"text\"/\"autoEmbed\") field, so $vectorSearch has nothing to search.");
        }
    }

    private static void ValidateVectorField(BsonDocument field, string where, List<string> errors)
    {
        if (!field.TryGetValue("numDimensions", out var dims) || !IsWholeNumber(dims, out var n) || n < 1 || n > MaxVectorDimensions)
        {
            errors.Add($"{where}.numDimensions must be a whole number from 1 to {MaxVectorDimensions}, matching your embedding model.");
        }
        if (!field.TryGetValue("similarity", out var sim) || !sim.IsString || !Similarities.Contains(sim.AsString))
        {
            errors.Add($"{where}.similarity must be \"cosine\", \"euclidean\" or \"dotProduct\".");
        }
        if (field.TryGetValue("quantization", out var q) && (!q.IsString || !Quantizations.Contains(q.AsString)))
        {
            errors.Add($"{where}.quantization must be \"none\", \"scalar\" or \"binary\".");
        }
    }

    private static bool IsWholeNumber(BsonValue value, out long number)
    {
        number = 0;
        switch (value.BsonType)
        {
            case BsonType.Int32:
                number = value.AsInt32;
                return true;
            case BsonType.Int64:
                number = value.AsInt64;
                return true;
            case BsonType.Double when Math.Abs(value.AsDouble % 1) < double.Epsilon && Math.Abs(value.AsDouble) < long.MaxValue:
                number = (long)value.AsDouble;
                return true;
            default:
                return false;
        }
    }
}
