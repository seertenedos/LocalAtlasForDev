using System.Text.Json.Nodes;
using DbOversight.Core.Queries;

namespace DbOversight.Core.QueryCheck;

/// <summary>A view: the collection or view it reads, and the pipeline it adds, as relaxed extended JSON.</summary>
public sealed record ViewDefinition(string Name, string On, string PipelineJson)
{
    /// <summary>
    /// The operation as the server ran it. The profiler records a query on a view as it was sent, without the
    /// view's own stages. Returns the same instance when the query is not on a view.
    /// </summary>
    public static ProfiledOperation Expand(ProfiledOperation op, IReadOnlyList<ViewDefinition> views)
    {
        var stages = new List<JsonNode?>();
        var source = op.Collection;
        var isView = false;
        // A view can read another view. The server forbids cycles; the count guards against one all the same.
        for (var depth = 0; depth <= views.Count && views.FirstOrDefault(v => v.Name == source) is { } view; depth++)
        {
            stages.InsertRange(0, (JsonNode.Parse(view.PipelineJson) as JsonArray ?? []).Select(s => s?.DeepClone()));
            source = view.On;
            isView = true;
        }
        if (!isView) return op;

        if (op.Pipeline is not null) stages.AddRange(op.Pipeline.Select(s => s?.DeepClone()));
        if (op.Filter is not null) stages.Add(new JsonObject { ["$match"] = op.Filter.DeepClone() });
        if (op.Sort is not null) stages.Add(new JsonObject { ["$sort"] = op.Sort.DeepClone() });
        return op with { Pipeline = new JsonArray([.. stages]) };
    }
}
