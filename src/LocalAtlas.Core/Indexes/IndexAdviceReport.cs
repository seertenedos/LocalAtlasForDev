using System.Text.Json;
using LocalAtlas.Core.Queries;

namespace LocalAtlas.Core.Indexes;

/// <summary>An index worth trying, with the query shapes that led to it. A suggestion, not a certainty.</summary>
public sealed record IndexSuggestion(
    string Database, string Collection, IReadOnlyList<IndexKey> Keys, string Why, string? Note,
    string CreateCommand, IReadOnlyList<QueryShapeStats> Queries);

public sealed record DeclinedAdvice(QueryShapeStats Query, string Reason);

/// <summary>A wasteful query that an existing index has the right keys for. The index may be newer than the runs.</summary>
public sealed record CoveredQuery(QueryShapeStats Query, string IndexName);

public sealed record IndexAdviceReport(
    IReadOnlyList<IndexSuggestion> Suggestions,
    IReadOnlyList<DeclinedAdvice> Declined,
    IReadOnlyList<CoveredQuery> AlreadyCovered,
    IReadOnlyList<UnusedIndex> Unused,
    IReadOnlyList<RedundantIndex> Redundant)
{
    /// <summary>A query reading at least this many documents per document returned is worth advice.</summary>
    public const double WastefulRatio = 10;

    public static IndexAdviceReport Build(SlowQueryReport queries, IReadOnlyList<CollectionIndexes> collections, DateTimeOffset now)
    {
        var suggestions = new Dictionary<string, (IndexAdvice.Suggest Advice, List<QueryShapeStats> Queries, List<string> Whys)>();
        var declined = new List<DeclinedAdvice>();
        var covered = new List<CoveredQuery>();

        foreach (var query in queries.Queries.Where(NeedsAttention))
        {
            var existing = collections
                .FirstOrDefault(c => c.Database == query.Shape.Database && c.Collection == query.Shape.Collection)?.Indexes;
            if (existing is null)
            {
                declined.Add(new DeclinedAdvice(query,
                    $"{query.Shape.Database}.{query.Shape.Collection} is not a regular collection. It may be a view or a time-series collection, where this advice does not apply, or it has been dropped."));
                continue;
            }
            switch (IndexAdvisor.Advise(query.Shape, existing))
            {
                case IndexAdvice.Suggest suggest:
                    var key = $"{query.Shape.Database}.{query.Shape.Collection}|{string.Join(",", suggest.Keys.Select(k => $"{k.Field}:{k.Kind}"))}";
                    if (!suggestions.TryGetValue(key, out var group))
                        suggestions[key] = group = (suggest, [], []);
                    group.Queries.Add(query);
                    if (!group.Whys.Contains(suggest.Why)) group.Whys.Add(suggest.Why);
                    break;
                case IndexAdvice.Declined decline:
                    declined.Add(new DeclinedAdvice(query, decline.Reason));
                    break;
                case IndexAdvice.Covered cover:
                    covered.Add(new CoveredQuery(query, cover.IndexName));
                    break;
            }
        }

        var ordered = suggestions.Values
            .Select(g =>
            {
                var shape = g.Queries[0].Shape;
                return new IndexSuggestion(
                    shape.Database, shape.Collection, g.Advice.Keys, string.Join(", or ", g.Whys), g.Advice.Note,
                    CreateCommand(shape.Database, shape.Collection, g.Advice.Keys), g.Queries);
            })
            .OrderByDescending(s => s.Queries.Sum(q => q.DocsExamined))
            .ToList();

        return new IndexAdviceReport(
            ordered, declined, covered,
            IndexUsageAnalyzer.FindUnused(collections, now),
            IndexUsageAnalyzer.FindRedundant(collections));
    }

    /// <summary>
    /// Collection scans and in-memory sorts always qualify. A high ratio qualifies too, unless the query returns a
    /// summary such as a count, where reading many documents per result is normal.
    /// </summary>
    private static bool NeedsAttention(QueryShapeStats query) =>
        query.CollectionScan || query.InMemorySort || (!query.ReturnsSummary && query.ExaminedPerReturned >= WastefulRatio);

    private static string CreateCommand(string database, string collection, IReadOnlyList<IndexKey> keys)
    {
        var fields = string.Join(", ", keys.Select(k => $"{JsonSerializer.Serialize(k.Field, Relaxed)}: {k.Kind}"));
        return $"db.getSiblingDB({JsonSerializer.Serialize(database, Relaxed)}).getCollection({JsonSerializer.Serialize(collection, Relaxed)}).createIndex({{ {fields} }})";
    }

    private static readonly JsonSerializerOptions Relaxed = new() { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
}
