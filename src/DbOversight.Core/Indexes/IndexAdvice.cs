namespace DbOversight.Core.Indexes;

/// <summary>What the advisor says about one query shape.</summary>
public abstract record IndexAdvice
{
    private IndexAdvice() { }

    /// <summary>Create this index. Why names the role of each field. Note holds anything the reader should weigh.</summary>
    public sealed record Suggest(IndexPlan Plan, string Why, string? Note = null) : IndexAdvice
    {
        public IReadOnlyList<IndexKey> Keys => Plan.Keys;
    }

    /// <summary>An existing index already has the keys the advisor would suggest.</summary>
    public sealed record Covered(string IndexName) : IndexAdvice;

    /// <summary>An existing index has the keys, but it is hidden from the query planner. MongoDB refuses a second one like it.</summary>
    public sealed record CoveredByHidden(string IndexName) : IndexAdvice;

    /// <summary>The advisor does not understand this shape well enough to suggest an index, and says why.</summary>
    public sealed record Declined(string Reason) : IndexAdvice;

    /// <summary>No index would help, for example a query with no filter and no sort.</summary>
    public sealed record NotNeeded(string Reason) : IndexAdvice;
}
