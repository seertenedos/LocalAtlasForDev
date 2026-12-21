using System.Text.Json.Nodes;
using LocalAtlas.Core.Models;
using LocalAtlas.Core.Queries;

namespace LocalAtlas.Core.Health;

public sealed record AttentionItem(string Text, string Href);

/// <summary>What the developer should look at next, most urgent first, each with the page that explains it.</summary>
public static class Attention
{
    public static IReadOnlyList<AttentionItem> From(IReadOnlyList<SetupStepResult> setup, SlowQueryReport queries)
    {
        ArgumentNullException.ThrowIfNull(setup);
        ArgumentNullException.ThrowIfNull(queries);
        var items = new List<AttentionItem>();

        var failed = setup.Count(s => s.State == StepState.Failed);
        if (failed > 0)
        {
            items.Add(new($"{failed} setup {(failed == 1 ? "check fails" : "checks fail")}", "/setup"));
        }

        var scans = queries.Queries.Count(q => q.CollectionScan && HasFilter(q.Shape.Representative));
        if (scans > 0)
        {
            items.Add(new($"{scans} {(scans == 1 ? "query scans" : "queries scan")} a whole collection", "/slow-queries"));
        }
        return items;
    }

    /// <summary>Reading a whole collection on purpose, with no filter, is not something an index can improve.</summary>
    private static bool HasFilter(ProfiledOperation op) =>
        (op.Pipeline is { Count: > 0 } pipeline ? pipeline[0]?["$match"] as JsonObject : op.Filter) is { Count: > 0 };
}
