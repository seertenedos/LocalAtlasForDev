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
        var needs = new List<(IndexAdvice.Suggest Advice, QueryShapeStats Query)>();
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
                    needs.Add((suggest, query));
                    break;
                case IndexAdvice.Declined decline:
                    declined.Add(new DeclinedAdvice(query, decline.Reason));
                    break;
                case IndexAdvice.Covered cover:
                    covered.Add(new CoveredQuery(query, cover.IndexName));
                    break;
            }
        }

        var ordered = needs
            .GroupBy(n => (n.Query.Shape.Database, n.Query.Shape.Collection))
            .SelectMany(g => Merge(g.ToList()).Select(m => new IndexSuggestion(
                g.Key.Database, g.Key.Collection, m.Plan.Keys,
                string.Join(", or ", m.Needs.Select(n => n.Advice.Why).Distinct()),
                m.Needs.Select(n => n.Advice.Note).OfType<string>().Distinct().ToList() is { Count: > 0 } notes ? string.Join(" ", notes) : null,
                CreateCommand(g.Key.Database, g.Key.Collection, m.Plan.Keys),
                m.Needs.Select(n => n.Query).ToList())))
            .OrderByDescending(s => s.Queries.Sum(q => q.DocsExamined))
            .ToList();

        return new IndexAdviceReport(
            ordered, declined, covered,
            IndexUsageAnalyzer.FindUnused(collections, now),
            IndexUsageAnalyzer.FindRedundant(collections));
    }

    /// <summary>
    /// The fewest indexes that serve every need, near enough: longest first, and a need that an index already chosen
    /// can serve joins it instead of adding another. The shortest such index is the closest fit.
    /// </summary>
    private static List<(IndexPlan Plan, List<(IndexAdvice.Suggest Advice, QueryShapeStats Query)> Needs)> Merge(
        List<(IndexAdvice.Suggest Advice, QueryShapeStats Query)> needs)
    {
        var chosen = new List<(IndexPlan Plan, List<(IndexAdvice.Suggest Advice, QueryShapeStats Query)> Needs)>();
        foreach (var need in needs.OrderByDescending(n => n.Advice.Keys.Count))
        {
            var fit = chosen
                .Select((c, i) => (Index: i, Plan: c.Plan.ServeAlso(need.Advice.Plan)))
                .Where(c => c.Plan is not null)
                .OrderBy(c => c.Plan!.Keys.Count)
                .FirstOrDefault();
            if (fit.Plan is null) chosen.Add((need.Advice.Plan, [need]));
            else
            {
                chosen[fit.Index].Needs.Add(need);
                chosen[fit.Index] = (fit.Plan, chosen[fit.Index].Needs);
            }
        }
        return chosen;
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
