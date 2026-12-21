namespace LocalAtlas.Core.Indexes;

/// <summary>An index no query has used since the server started counting.</summary>
/// <param name="TrackedFor">How long the server has been counting. Short periods prove little.</param>
/// <param name="Caution">Set when the index does a job besides speeding up queries, so dropping it changes behaviour.</param>
public sealed record UnusedIndex(string Database, string Collection, IndexInfo Index, TimeSpan? TrackedFor, string? Caution);

/// <summary>An index whose keys are the leading keys of another index, which can answer the same queries.</summary>
public sealed record RedundantIndex(string Database, string Collection, IndexInfo Index, IndexInfo CoveredBy);

/// <summary>Finds indexes that cost writes and disk but may not be earning their keep.</summary>
public static class IndexUsageAnalyzer
{
    public static IReadOnlyList<UnusedIndex> FindUnused(IReadOnlyList<CollectionIndexes> collections, DateTimeOffset now) =>
        (from collection in collections
         from index in collection.Indexes
         where index.Name != "_id_" && index.Ops == 0
         select new UnusedIndex(
             collection.Database, collection.Collection, index,
             index.Since is { } since ? now - since : null,
             index.Unique ? "This is a unique index. It stops duplicate values even when no query reads it."
             : index.TtlSeconds is not null ? "This is a TTL index. It makes documents expire even when no query reads it."
             : null)).ToList();

    public static IReadOnlyList<RedundantIndex> FindRedundant(IReadOnlyList<CollectionIndexes> collections)
    {
        var result = new List<RedundantIndex>();
        foreach (var collection in collections)
        {
            foreach (var index in collection.Indexes)
            {
                // An index with its own job (uniqueness, expiry, a subset of documents) is not replaceable by a longer one.
                if (index.Name == "_id_" || !index.IsPlain || index.Unique || index.TtlSeconds is not null) continue;
                var coveredBy = collection.Indexes
                    .Where(other => other.IsPlain && other.Keys.Count > index.Keys.Count && IsPrefix(index.Keys, other.Keys))
                    .OrderBy(other => other.Keys.Count)
                    .FirstOrDefault();
                if (coveredBy is not null)
                    result.Add(new RedundantIndex(collection.Database, collection.Collection, index, coveredBy));
            }
        }
        return result;
    }

    /// <summary>Same leading fields, with directions all equal or all reversed (an index can be walked backwards).</summary>
    private static bool IsPrefix(IReadOnlyList<IndexKey> shorter, IReadOnlyList<IndexKey> longer)
    {
        var pairs = shorter.Zip(longer).ToList();
        return pairs.All(p => p.First.Field == p.Second.Field) &&
               (pairs.All(p => p.First.Kind == p.Second.Kind) || pairs.All(p => p.First.Kind != p.Second.Kind));
    }
}
