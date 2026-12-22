using DbOversight.Core.Models;
using DbOversight.Core.Search;
using MongoDB.Bson;
using MongoDB.Bson.IO;

namespace DbOversight.Infrastructure.Search;

/// <summary>Turns one $listSearchIndexes document into a SearchIndexInfo, tolerating missing fields.</summary>
public static class SearchIndexDocumentMapper
{
    private static readonly JsonWriterSettings EditorJson = new() { OutputMode = JsonOutputMode.RelaxedExtendedJson, Indent = true };

    public static SearchIndexInfo Map(string database, string collection, BsonDocument doc)
    {
        ArgumentNullException.ThrowIfNull(doc);
        var definition = doc.TryGetValue("latestDefinition", out var d) && d.IsBsonDocument ? d.AsBsonDocument : new BsonDocument();
        return new SearchIndexInfo(
            database,
            collection,
            StringOrNull(doc, "name") ?? "",
            SearchIndexStatusParser.ParseType(StringOrNull(doc, "type")),
            SearchIndexStatusParser.Parse(StringOrNull(doc, "status")),
            doc.TryGetValue("queryable", out var q) && q.IsBoolean && q.AsBoolean,
            definition.ToJson(EditorJson),
            StringOrNull(doc, "id"),
            FindMessage(doc));
    }

    /// <summary>mongot puts the reason for a failure at the top level or per host, on the main or staged index.</summary>
    private static string? FindMessage(BsonDocument doc)
    {
        var top = StringOrNull(doc, "message");
        if (top is not null)
        {
            return top;
        }
        if (!doc.TryGetValue("statusDetail", out var details) || !details.IsBsonArray)
        {
            return null;
        }
        foreach (var host in details.AsBsonArray.Where(h => h.IsBsonDocument).Select(h => h.AsBsonDocument))
        {
            var message = StringOrNull(host, "message")
                ?? NestedMessage(host, "mainIndex")
                ?? NestedMessage(host, "stagedIndex");
            if (message is not null)
            {
                return message;
            }
        }
        return null;
    }

    private static string? NestedMessage(BsonDocument host, string key) =>
        host.TryGetValue(key, out var v) && v.IsBsonDocument ? StringOrNull(v.AsBsonDocument, "message") : null;

    private static string? StringOrNull(BsonDocument doc, string key) =>
        doc.TryGetValue(key, out var v) && v.IsString && v.AsString.Length > 0 ? v.AsString : null;
}
