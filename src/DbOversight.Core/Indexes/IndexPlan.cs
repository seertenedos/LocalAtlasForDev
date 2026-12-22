namespace DbOversight.Core.Indexes;

/// <summary>Fields an index needs side by side. Their order among themselves does not matter to the query.</summary>
/// <param name="IsSort">The fields give a sort order, so their directions matter.</param>
public sealed record IndexPlanBlock(IReadOnlyList<IndexKey> Keys, bool IsSort = false);

/// <summary>
/// The index a query needs, as blocks in a fixed order: equality fields, then each sort field, then range fields.
/// Keeping the freedom inside a block lets one index serve several queries: { region, customer } and
/// { customer, region } are the same need, and { customer } fits at the front of either.
/// </summary>
public sealed record IndexPlan(IReadOnlyList<IndexPlanBlock> Blocks)
{
    public IReadOnlyList<IndexKey> Keys => Blocks.SelectMany(b => b.Keys).ToList();

    public static IndexPlan From(IEnumerable<IndexKey> equality, IEnumerable<IndexKey> sort, IEnumerable<IndexKey> range)
    {
        var blocks = new List<IndexPlanBlock> { new(equality.ToList()) };
        blocks.AddRange(sort.Select(k => new IndexPlanBlock([k], IsSort: true)));
        blocks.Add(new(range.ToList()));
        return new IndexPlan(blocks.Where(b => b.Keys.Count > 0).ToList());
    }

    /// <summary>
    /// This plan, with its free choices narrowed so that its leading fields also serve <paramref name="other"/>.
    /// Null when no order of this plan's fields does.
    /// </summary>
    public IndexPlan? ServeAlso(IndexPlan other)
    {
        var remaining = new LinkedList<IndexPlanBlock>(Blocks);
        var result = new List<IndexPlanBlock>();
        var directions = new List<bool>();

        foreach (var need in other.Blocks)
        {
            var wanted = need.Keys.ToDictionary(k => k.Field);
            while (wanted.Count > 0)
            {
                if (remaining.First is not { } first) return null;
                remaining.RemoveFirst();
                var used = first.Value.Keys.Where(k => wanted.ContainsKey(k.Field)).ToList();
                var left = first.Value.Keys.Except(used).ToList();
                // Either the block goes entirely to this need, or this need is met and the rest of the block follows it.
                if (used.Count == 0 || (left.Count > 0 && used.Count < wanted.Count)) return null;

                if (need.IsSort) directions.AddRange(used.Select(k => k.Kind == wanted[k.Field].Kind));
                foreach (var key in used) wanted.Remove(key.Field);
                result.Add(first.Value with { Keys = used });
                if (left.Count > 0) remaining.AddFirst(first.Value with { Keys = left });
            }
        }
        // An index can be walked backwards, so every direction may be reversed, but not only some.
        return directions.Distinct().Count() > 1 ? null : new IndexPlan([.. result, .. remaining]);
    }
}
