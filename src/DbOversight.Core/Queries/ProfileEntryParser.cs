using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace DbOversight.Core.Queries;

/// <summary>
/// Reads one system.profile document, given as relaxed extended JSON, into a <see cref="ProfiledOperation"/>.
/// Returns null for anything that is not a query against user data.
/// </summary>
public static class ProfileEntryParser
{
    private static readonly string[] SearchStages = ["$search", "$searchMeta", "$vectorSearch"];

    public static ProfiledOperation? Parse(string json)
    {
        JsonObject? doc;
        try { doc = JsonNode.Parse(json) as JsonObject; }
        catch (JsonException) { return null; }
        if (doc is null) return null;

        var ns = Text(doc["ns"]);
        var op = Text(doc["op"]);
        var separator = ns?.IndexOf('.') ?? -1;
        if (ns is null || op is null || separator <= 0) return null;
        var database = ns[..separator];
        var collection = ns[(separator + 1)..];
        if (UserDatabases.IsSystem(database) || collection.StartsWith("system.", StringComparison.Ordinal)) return null;

        var isGetMore = op == "getmore";
        // A getMore entry describes only the cursor. The query is in originatingCommand.
        var command = (isGetMore ? doc["originatingCommand"] : doc["command"]) as JsonObject;
        if (command is null) return null;

        QueryKind kind;
        JsonObject? filter = null, sort = null;
        JsonArray? pipeline = null;
        long returned = Number(doc["nreturned"]);
        if (op == "update")
        {
            kind = QueryKind.Update;
            filter = command["q"] as JsonObject;
            sort = command["sort"] as JsonObject; // updateOne takes a sort since MongoDB 8.0
            returned = Number(doc["nMatched"]);
        }
        else if (op == "remove")
        {
            kind = QueryKind.Delete;
            filter = command["q"] as JsonObject;
            returned = Number(doc["ndeleted"]);
        }
        else if (op == "bulkWrite")
        {
            // The client-level bulkWrite of MongoDB 8. Each of its operations has its own entry; inserts are not queries.
            if (!command.ContainsKey("update") && !command.ContainsKey("delete")) return null;
            kind = command.ContainsKey("update") ? QueryKind.Update : QueryKind.Delete;
            filter = command["filter"] as JsonObject;
            sort = command["sort"] as JsonObject;
            returned = Number(doc[kind == QueryKind.Update ? "nMatched" : "ndeleted"]);
        }
        else if (command.ContainsKey("find"))
        {
            kind = QueryKind.Find;
            filter = command["filter"] as JsonObject;
            sort = command["sort"] as JsonObject;
        }
        else if (command.ContainsKey("aggregate"))
        {
            kind = QueryKind.Aggregate;
            pipeline = command["pipeline"] as JsonArray ?? [];
            // A pipeline ending in $out or $merge returns nothing to the client. What it wrote is its result.
            if ((pipeline.LastOrDefault() as JsonObject)?.FirstOrDefault().Key is "$out" or "$merge")
                returned = Number(doc["ninserted"]) + Number(doc["nMatched"]);
        }
        else if (command.ContainsKey("count"))
        {
            kind = QueryKind.Count;
            filter = command["query"] as JsonObject;
        }
        else if (command.ContainsKey("distinct"))
        {
            kind = QueryKind.Distinct;
            filter = command["query"] as JsonObject;
        }
        else if (command.ContainsKey("findAndModify"))
        {
            kind = QueryKind.FindAndModify;
            filter = command["query"] as JsonObject;
            sort = command["sort"] as JsonObject;
        }
        else
        {
            return null;
        }

        var firstStage = (pipeline?.FirstOrDefault() as JsonObject)?.FirstOrDefault().Key;
        return new ProfiledOperation
        {
            Database = database,
            Collection = collection,
            Kind = kind,
            IsGetMore = isGetMore,
            Filter = filter,
            Sort = sort is { Count: > 0 } ? sort : null,
            Pipeline = pipeline,
            HasCollation = command["collation"] is JsonObject,
            HasHint = command["hint"] is not null,
            DistinctKey = kind == QueryKind.Distinct ? Text(command["key"]) : null,
            IsSearch = firstStage is not null && SearchStages.Contains(firstStage),
            PlanSummary = Text(doc["planSummary"]),
            KeysExamined = Number(doc["keysExamined"]),
            DocsExamined = Number(doc["docsExamined"]),
            Returned = returned,
            Millis = doc["micros"] is not null ? Number(doc["micros"]) / 1000.0 : Number(doc["millis"]),
            HasSortStage = doc["hasSortStage"] is JsonValue v && v.TryGetValue<bool>(out var b) && b,
            AppName = Text(doc["appName"]),
            Timestamp = Date(doc["ts"]),
            ServerShapeHash = Text(doc["queryShapeHash"]),
            CommandJson = command.ToJsonString(),
        };
    }

    private static string? Text(JsonNode? node) =>
        node is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;

    /// <summary>Reads a plain number or the {"$numberLong": "5"} form.</summary>
    private static long Number(JsonNode? node)
    {
        if (node is JsonObject wrapped) node = wrapped["$numberLong"] ?? wrapped["$numberInt"] ?? wrapped["$numberDouble"];
        if (node is not JsonValue v) return 0;
        if (v.TryGetValue<long>(out var l)) return l;
        if (v.TryGetValue<double>(out var d)) return (long)d;
        return v.TryGetValue<string>(out var s) && long.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out l) ? l : 0;
    }

    /// <summary>Reads {"$date": "ISO text"} or {"$date": {"$numberLong": "millis"}}.</summary>
    private static DateTimeOffset Date(JsonNode? node)
    {
        var inner = (node as JsonObject)?["$date"];
        if (Text(inner) is { } iso &&
            DateTimeOffset.TryParse(iso, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var parsed))
            return parsed;
        return inner is null ? default : DateTimeOffset.FromUnixTimeMilliseconds(Number(inner));
    }
}
