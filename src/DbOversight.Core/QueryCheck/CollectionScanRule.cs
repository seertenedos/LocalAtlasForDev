using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using DbOversight.Core.Queries;

namespace DbOversight.Core.QueryCheck;

public enum ScanVerdict
{
    /// <summary>Nothing was scanned.</summary>
    None,
    /// <summary>The whole collection was read, and the query asked for just that: no filter and no sort.</summary>
    WholeCollection,
    /// <summary>The query filtered, sorted or joined, and the server had to scan to answer it.</summary>
    Scan,
}

/// <summary>
/// Decides whether one profiled operation should fail a build. A filter, sort or join that scans is a fault however
/// small the test data is, because the server scans only when no index fits. Reading everything on purpose is not.
/// </summary>
public static partial class CollectionScanRule
{
    /// <summary>After one of these a $match works on computed results, which no index can serve.</summary>
    private static readonly HashSet<string> StagesThatEndTheScan =
    [
        "$group", "$bucket", "$bucketAuto", "$sortByCount", "$count", "$facet", "$limit", "$skip", "$sample",
        "$setWindowFields", "$densify", "$fill", "$out", "$merge",
    ];

    public static (ScanVerdict Verdict, string? Note) Judge(ProfiledOperation op)
    {
        // A change stream reads the oplog, which the profiler reports as a scan of the watched collection.
        if (FirstStage(op) == "$changeStream") return (ScanVerdict.None, null);

        var plans = PlanStage().Matches(op.PlanSummary ?? "").Select(m => m.Value).ToList();
        var scans = plans.Count(p => p == "COLLSCAN");
        var joined = op.Pipeline is null ? [] : Joined(op.Pipeline).ToList();
        var joins = joined.Count;
        var names = string.Join(", ", joined.Distinct());

        if (scans == 0)
        {
            // The plan summary often names only the first collection. Every document found through an index costs at
            // least one index key, so more documents than keys means that a joined collection was scanned.
            return joins > 0 && !op.IsSearch && op.DocsExamined > op.KeysExamined
                ? (ScanVerdict.Scan, $"A joined collection was scanned ({names}). Check that the fields it is joined on have an index.")
                : (ScanVerdict.None, null);
        }

        if (joins > 0 && (scans > 1 || op.IsSearch))
            return (ScanVerdict.Scan, $"A joined collection was scanned ({names}). Check that the fields it is joined on have an index.");
        if (HasFilterOrSort(op)) return (ScanVerdict.Scan, null);
        if (joins > 0 && plans.Count <= joins)
            return (ScanVerdict.Scan, $"The server does not report how it read the joined collection ({names}). Check that the fields it is joined on have an index, then allow this collection if they do.");
        return (ScanVerdict.WholeCollection, null);
    }

    private static string? FirstStage(ProfiledOperation op) => (op.Pipeline?.FirstOrDefault() as JsonObject)?.FirstOrDefault().Key;

    private static bool HasFilterOrSort(ProfiledOperation op)
    {
        if (op.Pipeline is null) return op.Filter is { Count: > 0 } || op.Sort is not null;
        foreach (var stage in op.Pipeline.OfType<JsonObject>())
        {
            var (name, body) = stage.FirstOrDefault();
            if (name is "$match" or "$sort" && body is JsonObject { Count: > 0 }) return true;
            if (name == "$geoNear") return true;
            if (name is null || StagesThatEndTheScan.Contains(name)) return false;
        }
        return false;
    }

    /// <summary>
    /// The collection each lookup reads, at any depth. A $unionWith of a whole collection looks nothing up.
    /// </summary>
    private static IEnumerable<string> Joined(JsonNode? node)
    {
        if (node is JsonArray array) return array.SelectMany(Joined);
        if (node is not JsonObject obj) return [];
        return obj.SelectMany(p =>
        {
            var spec = p.Value as JsonObject;
            var from = p.Key switch
            {
                "$lookup" or "$graphLookup" => spec?["from"]?.ToString() ?? "$documents",
                "$unionWith" when spec?["pipeline"] is JsonArray { Count: > 0 } => spec["coll"]?.ToString() ?? "$documents",
                _ => null,
            };
            return from is null ? Joined(p.Value) : Joined(p.Value).Prepend(from);
        });
    }

    // "COLLSCAN", "IXSCAN { a: 1 }", "EXPRESS_IXSCAN { _id: 1 }", "IDHACK", "EOF", joined with commas.
    [GeneratedRegex(@"(?<![\w{])[A-Z][A-Z_]{2,}(?=$|,| \{)")]
    private static partial Regex PlanStage();
}
