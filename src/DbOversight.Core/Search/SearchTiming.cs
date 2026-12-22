using MongoDB.Bson;

namespace DbOversight.Core.Search;

/// <summary>One part of the search engine's work and how long it took.</summary>
public sealed record SearchPhase(string Name, double Milliseconds);

/// <summary>
/// Where a search spent its time, read from explain. Every part is optional: explain's layout belongs to
/// mongot and can change, and a missing figure must not hide the results.
/// </summary>
public sealed record SearchTiming(
    IReadOnlyList<SearchPhase> Phases,
    long? IndexedDocuments,
    long? Segments,
    long? VectorsCompared,
    long DroppedByLookup)
{
    public static SearchTiming Read(BsonDocument explain)
    {
        ArgumentNullException.ThrowIfNull(explain);
        var stages = Array(explain, "stages");
        var engine = stages.SelectMany(s => s.Elements).Where(e => e.Value.IsBsonDocument)
            .Select(e => Child(e.Value.AsBsonDocument, "explain")).FirstOrDefault(e => e is not null);

        var query = Child(engine, "query");
        var phases = new (string Name, double? Ms)[]
        {
            ("Preparing and looking up", QueryMillis(query, "context")),
            ("Matching", QueryMillis(query, "match")),
            ("Scoring", QueryMillis(query, "score")),
            ("Collecting and sorting", Millis(Child(Child(engine, "collectors"), "allCollectorStats"))),
            ("Highlighting", Millis(Child(Child(engine, "highlight"), "stats"))),
            ("Building results", Millis(Child(Child(engine, "resultMaterialization"), "stats"))),
        };
        var lucene = Child(Child(engine, "metadata"), "lucene");
        var vectorSegments = Array(engine, "luceneVectorSegmentStats");
        return new SearchTiming(
            phases.Where(p => p.Ms > 0).Select(p => new SearchPhase(p.Name, p.Ms!.Value)).ToList(),
            (long?)Number(lucene, "totalDocs"),
            (long?)Number(lucene, "totalSegments"),
            vectorSegments.Count == 0 ? null : (long)vectorSegments.Sum(s => Number(s, "visitedDocCount") ?? 0),
            (long)stages.Sum(s => Number(Child(s, "$_internalSearchIdLookup"), "numDocsFilteredByIdLookup") ?? 0));
    }

    private static BsonDocument? Child(BsonDocument? parent, string name) =>
        parent is not null && parent.TryGetValue(name, out var v) && v.IsBsonDocument ? v.AsBsonDocument : null;

    private static List<BsonDocument> Array(BsonDocument? parent, string name) =>
        parent is not null && parent.TryGetValue(name, out var v) && v.IsBsonArray
            ? v.AsBsonArray.Where(x => x.IsBsonDocument).Select(x => x.AsBsonDocument).ToList()
            : [];

    /// <summary>
    /// The query is a tree: searching several fields gives one clause for each. The time can sit on the parent, on
    /// the clauses or on both, so each level counts whichever is larger rather than adding a time twice.
    /// </summary>
    private static double QueryMillis(BsonValue? node, string part) => node switch
    {
        BsonDocument d when d.Contains("stats") =>
            Math.Max(Millis(Child(Child(d, "stats"), part)) ?? 0, QueryMillis(Child(d, "args"), part)),
        BsonDocument d => d.Values.Sum(v => QueryMillis(v, part)),
        BsonArray a => a.Sum(v => QueryMillis(v, part)),
        _ => 0,
    };

    private static double? Millis(BsonDocument? stats) => Number(stats, "millisElapsed");

    private static double? Number(BsonDocument? parent, string name) =>
        parent is not null && parent.TryGetValue(name, out var v) && v.IsNumeric ? v.ToDouble() : null;
}
