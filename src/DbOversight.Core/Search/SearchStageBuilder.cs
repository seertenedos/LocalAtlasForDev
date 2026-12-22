using System.Globalization;
using System.Text.RegularExpressions;
using DbOversight.Core.Models;
using MongoDB.Bson;

namespace DbOversight.Core.Search;

/// <summary>Turns the form, or pasted JSON, into the body of a $search or $vectorSearch stage.</summary>
public static partial class SearchStageBuilder
{
    public static string StageName(SearchIndexType type) => type == SearchIndexType.VectorSearch ? "$vectorSearch" : "$search";

    /// <summary>Null, with an error added, when the form is not complete.</summary>
    public static BsonDocument? FromForm(string indexName, SearchQueryInput input, List<string> errors)
    {
        ArgumentNullException.ThrowIfNull(input);
        var text = input.Text.Trim();
        if (text.Length == 0)
        {
            errors.Add("Type something to search for.");
        }
        var paths = input.Fields.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (input.Match == SearchMatch.Autocomplete && paths.Length != 1)
        {
            errors.Add("Autocomplete searches exactly one field. Enter its name.");
        }
        if (errors.Count > 0)
        {
            return null;
        }

        BsonValue path = paths.Length switch
        {
            0 => new BsonDocument("wildcard", "*"),
            1 => paths[0],
            _ => new BsonArray(paths),
        };
        var body = new BsonDocument { { "query", text }, { "path", path } };
        if (input.Fuzzy && input.Match != SearchMatch.Phrase)
        {
            body["fuzzy"] = new BsonDocument("maxEdits", 1);
        }
        var name = input.Match switch
        {
            SearchMatch.Phrase => "phrase",
            SearchMatch.Autocomplete => "autocomplete",
            _ => "text",
        };
        return new BsonDocument
        {
            { "index", indexName },
            { name, body },
            { "highlight", new BsonDocument("path", path.DeepClone()) },
            { "count", new BsonDocument("type", "total") },
            { "scoreDetails", true },
        };
    }

    /// <summary>numCandidates follows MongoDB's advice of at least 20 for each result wanted.</summary>
    public static BsonDocument SimilarTo(string indexName, string path, BsonValue vector, int limit) => new()
    {
        { "index", indexName },
        { "path", path },
        { "numCandidates", Math.Max(100, limit * 20) },
        { "limit", limit },
        { "queryVector", vector },
    };

    /// <summary>
    /// Accepts the stage with or without its $search or $vectorSearch wrapper. mongot falls back to an index
    /// called "default" when none is named, so the chosen index is filled in, and a different one is an error.
    /// </summary>
    public static BsonDocument? FromJson(SearchIndexInfo index, string json, List<string> errors)
    {
        ArgumentNullException.ThrowIfNull(index);
        var stageName = StageName(index.Type);
        if (json.TrimStart().StartsWith('['))
        {
            errors.Add($"Paste only the {stageName} stage, not the whole pipeline.");
            return null;
        }
        BsonDocument stage;
        try
        {
            stage = BsonDocument.Parse(json);
        }
        catch (Exception e) when (e is FormatException or InvalidOperationException or ArgumentException)
        {
            errors.Add($"The query is not valid JSON: {e.Message}");
            return null;
        }
        if (stage.ElementCount == 1 && stage.GetElement(0) is var only && only.Name.StartsWith('$'))
        {
            if (only.Name != stageName || !only.Value.IsBsonDocument)
            {
                errors.Add($"This index needs a {stageName} stage, but the query has {only.Name}.");
                return null;
            }
            stage = only.Value.AsBsonDocument;
        }
        if (stage.TryGetValue("index", out var named) && named != index.Name)
        {
            errors.Add($"The query names index '{named}', but '{index.Name}' is selected above.");
            return null;
        }
        if (named is null)
        {
            stage.InsertAt(0, new BsonElement("index", index.Name));
        }
        return stage;
    }

    /// <summary>
    /// The _id values the typed text could mean. The type is unknown, so an ObjectId, a number, a date, a UUID and the
    /// plain string are all tried; extended JSON such as { "$oid": "..." } is taken as it is.
    /// </summary>
    public static IReadOnlyList<BsonValue> ParseIds(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        text = text.Trim();
        if (text.Length == 0)
        {
            return [];
        }
        if (text[0] == '{')
        {
            try
            {
                return [BsonDocument.Parse($"{{ \"v\": {text} }}")["v"]];
            }
            catch (Exception e) when (e is FormatException or InvalidOperationException or ArgumentException)
            {
                return [text];
            }
        }
        var ids = new List<BsonValue> { text };
        if (ObjectIdCall().Match(text) is { Success: true } call)
        {
            ids.Add(ObjectId.Parse(call.Groups[1].Value));
        }
        else if (ObjectId.TryParse(text, out var oid))
        {
            ids.Add(oid);
        }
        if (Guid.TryParse(text, out var guid))
        {
            ids.Add(new BsonBinaryData(guid, GuidRepresentation.Standard));
        }
        if (long.TryParse(text, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var number))
        {
            ids.Add(number);
        }
        else if (double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var fraction))
        {
            ids.Add(fraction);
        }
        if (IsoDate().IsMatch(text) && DateTimeOffset.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var date))
        {
            ids.Add(new BsonDateTime(date.ToUnixTimeMilliseconds()));
        }
        return ids;
    }

    [GeneratedRegex("""^ObjectId\(["']([0-9a-fA-F]{24})["']\)$""")]
    private static partial Regex ObjectIdCall();

    [GeneratedRegex(@"^\d{4}-\d\d-\d\d")]
    private static partial Regex IsoDate();
}
