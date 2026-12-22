using System.Text.Json.Nodes;

namespace DbOversight.Core.Queries;

/// <summary>
/// A query with its values removed, so that all runs of the same code path group together.
/// The representative operation is kept so that the index advisor can read the real filter.
/// </summary>
public sealed record QueryShape
{
    /// <summary>Extended JSON wrappers for one typed value, such as a date or an ObjectId.</summary>
    private static readonly HashSet<string> TypedValueKeys =
    [
        "$date", "$oid", "$numberLong", "$numberInt", "$numberDouble", "$numberDecimal", "$binary", "$uuid",
        "$timestamp", "$minKey", "$maxKey", "$symbol", "$code", "$undefined",
    ];

    public required string Key { get; init; }
    public required string Database { get; init; }
    public required string Collection { get; init; }
    public required QueryKind Kind { get; init; }
    public string? FilterShape { get; init; }
    public string? SortShape { get; init; }
    public string? PipelineShape { get; init; }
    public bool HasCollation { get; init; }
    public bool IsSearch { get; init; }
    /// <summary>The first operation seen with this shape.</summary>
    public required ProfiledOperation Representative { get; init; }

    /// <summary>One line a developer can recognise, for example: find {"customerId":"?"} sort {"total":1}.</summary>
    public string Summary
    {
        get
        {
            var verb = Kind switch
            {
                QueryKind.FindAndModify => "findAndModify",
                _ => Kind.ToString().ToLowerInvariant(),
            };
            var body = PipelineShape ?? FilterShape ?? "{}";
            return SortShape is null ? $"{verb} {body}" : $"{verb} {body} sort {SortShape}";
        }
    }

    public static QueryShape From(ProfiledOperation op)
    {
        var filter = op.Filter is null ? null : Strip(op.Filter).ToJsonString();
        var sort = op.Sort?.ToJsonString();
        var pipeline = op.Pipeline is null ? null : StripPipeline(op.Pipeline).ToJsonString();
        var key = string.Join('|', $"{op.Database}.{op.Collection}", op.Kind, pipeline ?? filter ?? "{}", sort ?? "", op.HasCollation ? "collation" : "");
        return new QueryShape
        {
            Key = key,
            Database = op.Database,
            Collection = op.Collection,
            Kind = op.Kind,
            FilterShape = filter,
            SortShape = sort,
            PipelineShape = pipeline,
            HasCollation = op.HasCollation,
            IsSearch = op.IsSearch,
            Representative = op,
        };
    }

    private static JsonArray StripPipeline(JsonArray pipeline)
    {
        var result = new JsonArray();
        foreach (var stage in pipeline)
        {
            // The sort order is part of the shape, so a $sort stage is kept as written.
            var isSort = stage is JsonObject { Count: 1 } o && o.First().Key == "$sort";
            result.Add(isSort ? stage!.DeepClone() : Strip(stage));
        }
        return result;
    }

    /// <summary>Replaces every value with "?" and keeps field names, operators and field references.</summary>
    private static JsonNode Strip(JsonNode? node)
    {
        switch (node)
        {
            case JsonObject obj when obj.ContainsKey("$regularExpression") || obj.ContainsKey("$regex"):
                return new JsonObject { ["$regex"] = "?" };
            case JsonObject obj when obj.Count > 0 && obj.All(p => TypedValueKeys.Contains(p.Key)):
                return JsonValue.Create("?");
            case JsonObject obj:
                var copy = new JsonObject();
                foreach (var (name, value) in obj) copy[name] = Strip(value);
                return copy;
            case JsonArray array:
                var items = array.Select(Strip).ToList();
                // A list of plain values, such as an $in list, has the same shape at any length.
                if (items.Count > 0 && items.All(i => i is JsonValue v && v.TryGetValue<string>(out var s) && s == "?"))
                    return new JsonArray(JsonValue.Create("?"));
                return new JsonArray(items.ToArray());
            case JsonValue value when value.TryGetValue<string>(out var text) && text.StartsWith('$'):
                return JsonValue.Create(text);
            default:
                return JsonValue.Create("?");
        }
    }
}
