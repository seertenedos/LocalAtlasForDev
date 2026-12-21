using System.Text.Json.Nodes;

namespace LocalAtlas.Core.Queries;

/// <summary>
/// Per-shape totals of profiled queries, held in memory. Ranks by documents examined per document returned,
/// because development data is too small for time to show which queries are bad.
/// </summary>
public sealed class SlowQueryLog(int maxShapes = 500)
{
    private const int MaxExamples = 3;
    private static readonly string[] SummaryStages = ["$group", "$count", "$bucket", "$bucketAuto", "$sortByCount", "$facet"];

    private sealed class Entry(QueryShape shape, bool isInternal)
    {
        public bool IsInternal { get; } = isInternal;
        public QueryShape Shape { get; } = shape;
        public long Executions, DocsExamined, KeysExamined, Returned;
        public double TotalMillis, MaxMillis;
        public bool CollectionScan, LatestRunScanned, InMemorySort;
        public List<string> Plans { get; } = [];
        public DateTimeOffset FirstSeen = DateTimeOffset.MaxValue, LastSeen = DateTimeOffset.MinValue;
        public List<QueryExample> Examples { get; } = [];
    }

    private readonly Lock _gate = new();
    private readonly Dictionary<(bool Internal, string Shape), Entry> _entries = [];

    public void Add(ProfiledOperation op)
    {
        if (op.AppName is not null && op.AppName.StartsWith(LocalAtlasApp.Name, StringComparison.Ordinal)) return;
        var shape = QueryShape.From(op);
        // Kept apart, so a backup reading a whole collection never adds to the application's own find {}.
        var isInternal = LocalAtlasApp.IsStackHelper(op.AppName);
        var key = (isInternal, shape.Key);
        lock (_gate)
        {
            if (!_entries.TryGetValue(key, out var entry))
            {
                // Each kind has its own limit, so a backup of many collections cannot push out the application's queries.
                var sameKind = _entries.Where(e => e.Value.IsInternal == isInternal).ToList();
                if (sameKind.Count >= maxShapes)
                    _entries.Remove(sameKind.MinBy(e => e.Value.LastSeen).Key);
                _entries[key] = entry = new Entry(shape, isInternal);
            }

            // A getMore is a later batch of a run already counted.
            if (!op.IsGetMore) entry.Executions++;
            entry.DocsExamined += op.DocsExamined;
            entry.KeysExamined += op.KeysExamined;
            entry.Returned += op.Returned;
            entry.TotalMillis += op.Millis;
            entry.MaxMillis = Math.Max(entry.MaxMillis, op.Millis);
            if (op.PlanSummary is not null)
            {
                var scanned = op.PlanSummary.Contains("COLLSCAN", StringComparison.Ordinal);
                entry.CollectionScan |= scanned;
                if (op.Timestamp >= entry.LastSeen) entry.LatestRunScanned = scanned;
            }
            entry.InMemorySort |= op.HasSortStage;
            if (op.PlanSummary is not null && !entry.Plans.Contains(op.PlanSummary) && entry.Plans.Count < 5)
                entry.Plans.Add(op.PlanSummary);
            if (op.Timestamp < entry.FirstSeen) entry.FirstSeen = op.Timestamp;
            if (op.Timestamp > entry.LastSeen) entry.LastSeen = op.Timestamp;

            if (!op.IsGetMore)
            {
                entry.Examples.Add(new QueryExample(
                    op.CommandJson, op.DocsExamined, op.KeysExamined, op.Returned, op.Millis, op.PlanSummary, op.Timestamp));
                entry.Examples.Sort((a, b) => b.DocsExamined.CompareTo(a.DocsExamined));
                if (entry.Examples.Count > MaxExamples) entry.Examples.RemoveAt(MaxExamples);
            }
        }
    }

    public void Clear()
    {
        lock (_gate) _entries.Clear();
    }

    /// <param name="includeInternal">Also return queries made by mongot and the backup tools.</param>
    public SlowQueryReport Snapshot(bool includeInternal = false)
    {
        List<QueryShapeStats> all;
        lock (_gate)
        {
            all = _entries.Values.Where(e => includeInternal || !e.IsInternal).Select(e => new QueryShapeStats
            {
                Shape = e.Shape,
                IsInternal = e.IsInternal,
                Executions = e.Executions,
                DocsExamined = e.DocsExamined,
                KeysExamined = e.KeysExamined,
                Returned = e.Returned,
                TotalMillis = e.TotalMillis,
                MaxMillis = e.MaxMillis,
                CollectionScan = e.CollectionScan,
                LatestRunScanned = e.LatestRunScanned,
                InMemorySort = e.InMemorySort,
                PlanSummaries = e.Plans.ToList(),
                FirstSeen = e.FirstSeen,
                LastSeen = e.LastSeen,
                Examples = e.Examples.ToList(),
                ReturnsSummary = ReturnsSummary(e.Shape.Representative),
            }).ToList();
        }

        var ranked = all.Where(s => !s.Shape.IsSearch)
            .OrderByDescending(s => s.ExaminedPerReturned)
            .ThenByDescending(s => s.DocsExamined)
            .ThenBy(s => s.Shape.Key, StringComparer.Ordinal)
            .ToList();
        var search = all.Where(s => s.Shape.IsSearch)
            .OrderByDescending(s => s.TotalMillis)
            .ThenBy(s => s.Shape.Key, StringComparer.Ordinal)
            .ToList();
        return new SlowQueryReport(ranked, search);
    }

    private static bool ReturnsSummary(ProfiledOperation op) =>
        op.Kind is QueryKind.Count or QueryKind.Distinct ||
        (op.Pipeline?.Any(stage => stage is JsonObject o && o.Any(p => SummaryStages.Contains(p.Key))) ?? false);
}
