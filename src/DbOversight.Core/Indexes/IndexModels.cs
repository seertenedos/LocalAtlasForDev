namespace DbOversight.Core.Indexes;

/// <summary>One field of an index. Kind is "1", "-1", or a special type such as "text", "hashed" or "2dsphere".</summary>
public sealed record IndexKey(string Field, string Kind)
{
    public bool IsOrdered => Kind is "1" or "-1";
}

/// <summary>An index as mongod reports it, with its usage counter from $indexStats.</summary>
public sealed record IndexInfo
{
    public required string Name { get; init; }
    public required IReadOnlyList<IndexKey> Keys { get; init; }
    public bool Unique { get; init; }
    public bool Sparse { get; init; }
    /// <summary>Has a partialFilterExpression, so it holds only some documents.</summary>
    public bool Partial { get; init; }
    public bool Hidden { get; init; }
    public bool HasCollation { get; init; }
    /// <summary>expireAfterSeconds for a TTL index.</summary>
    public long? TtlSeconds { get; init; }
    /// <summary>Times the index was used since <see cref="Since"/>. Null when the server gave no usage figures.</summary>
    public long? Ops { get; init; }
    /// <summary>When the server started counting. It resets when mongod restarts or the index is rebuilt.</summary>
    public DateTimeOffset? Since { get; init; }

    /// <summary>
    /// An ordinary index that holds every document and that any query can use:
    /// ascending or descending keys only, not partial, sparse, hidden, wildcard or collated.
    /// </summary>
    public bool IsPlain =>
        !Partial && !Sparse && !Hidden && !HasCollation &&
        Keys.All(k => k.IsOrdered && !k.Field.Contains("$**", StringComparison.Ordinal));
}

public sealed record CollectionIndexes(string Database, string Collection, IReadOnlyList<IndexInfo> Indexes);
