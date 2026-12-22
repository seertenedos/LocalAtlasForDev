namespace DbOversight.Core.Indexes;

/// <summary>An index no query has used since the server started counting. Hidden ones are reported apart.</summary>
/// <param name="TrackedFor">How long the server has been counting. Short periods prove little.</param>
/// <param name="Caution">Set when the index does a job besides speeding up queries, so dropping it changes behaviour.</param>
public sealed record UnusedIndex(string Database, string Collection, IndexInfo Index, TimeSpan? TrackedFor, string? Caution);

/// <summary>An index whose keys are the leading keys of another index, which can answer the same queries.</summary>
/// <param name="Note">Set when the covering index is itself listed as unused, so following both lists would drop both.</param>
public sealed record RedundantIndex(string Database, string Collection, IndexInfo Index, IndexInfo CoveredBy, string? Note = null);

/// <summary>Finds indexes that cost writes and disk but may not be earning their keep.</summary>
public static class IndexUsageAnalyzer
{
    public static IReadOnlyList<UnusedIndex> FindUnused(IReadOnlyList<CollectionIndexes> collections, DateTimeOffset now) =>
        (from collection in collections
         from index in collection.Indexes
         where index.Name != "_id_" && index.Ops == 0 && !index.Hidden
         select new UnusedIndex(
             collection.Database, collection.Collection, index,
             index.Since is { } since ? now - since : null,
             Caution(collection, index))).ToList();

    private static string? Caution(CollectionIndexes collection, IndexInfo index)
    {
        var cautions = new[] { OtherJob(index), KeepOne(collection, index) }.OfType<string>().ToList();
        return cautions.Count == 0 ? null : string.Join(" ", cautions);
    }

    /// <summary>What the index does besides speeding up queries. Hiding it does not stop this, dropping it does.</summary>
    internal static string? OtherJob(IndexInfo index) =>
        index.Unique ? "This is a unique index. It stops duplicate values even when no query reads it."
        : index.TtlSeconds is not null ? "This is a TTL index. It makes documents expire even when no query reads it."
        : null;

    public static IReadOnlyList<RedundantIndex> FindRedundant(IReadOnlyList<CollectionIndexes> collections)
    {
        var result = new List<RedundantIndex>();
        foreach (var collection in collections)
        {
            foreach (var index in collection.Indexes)
            {
                var coveredBy = CoveringIndex(collection, index);
                if (coveredBy is null) continue;
                var note = NeedsKeepOneNote(index, coveredBy)
                    ? $"{coveredBy.Name} is itself unused. Keep one of the two: dropping both leaves these fields without an index."
                    : null;
                result.Add(new RedundantIndex(collection.Database, collection.Collection, index, coveredBy, note));
            }
        }
        return result;
    }

    /// <summary>The index that makes this one redundant: one in use if there is one, then the shortest. Null when none does.</summary>
    private static IndexInfo? CoveringIndex(CollectionIndexes collection, IndexInfo index)
    {
        // An index with its own job (uniqueness, expiry, a subset of documents) is not replaceable by a longer one.
        if (index.Name == "_id_" || !index.IsPlain || index.Unique || index.TtlSeconds is not null) return null;
        return collection.Indexes
            .Where(other => other.IsPlain && other.Keys.Count > index.Keys.Count && IsPrefix(index.Keys, other.Keys))
            .OrderBy(other => other.Ops == 0)
            .ThenBy(other => other.Keys.Count)
            .FirstOrDefault();
    }

    /// <summary>The longer index is unused but the shorter one is not, so the two lists point at different indexes.</summary>
    private static bool NeedsKeepOneNote(IndexInfo shorter, IndexInfo longer) => longer.Ops == 0 && shorter.Ops != 0;

    private static string? KeepOne(CollectionIndexes collection, IndexInfo unused)
    {
        var shorter = collection.Indexes.Where(i => CoveringIndex(collection, i) == unused && NeedsKeepOneNote(i, unused))
            .Select(i => i.Name).ToList();
        return shorter.Count == 0 ? null
            : $"{string.Join(", ", shorter)} is listed as redundant because of this index. Keep one of them: dropping both leaves these fields without an index.";
    }

    /// <summary>Same leading fields, with directions all equal or all reversed (an index can be walked backwards).</summary>
    private static bool IsPrefix(IReadOnlyList<IndexKey> shorter, IReadOnlyList<IndexKey> longer)
    {
        var pairs = shorter.Zip(longer).ToList();
        return pairs.All(p => p.First.Field == p.Second.Field) &&
               (pairs.All(p => p.First.Kind == p.Second.Kind) || pairs.All(p => p.First.Kind != p.Second.Kind));
    }
}
