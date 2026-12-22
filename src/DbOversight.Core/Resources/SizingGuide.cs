using DbOversight.Core.Search;

namespace DbOversight.Core.Resources;

public enum SizingTopic { ClusterStorage, ClusterMemory, SearchStorage, SearchMemory }

public sealed record SizingHint(SizingTopic Topic, string Title, string Text);

/// <summary>
/// Turns local figures into starting points for an Atlas cluster tier and search nodes. Rules of thumb only:
/// dev data is rarely production-sized, so the hints say what to measure and scale from, not which tier to buy.
/// </summary>
public static class SizingGuide
{
    public static IReadOnlyList<SizingHint> Hints(ResourceUsage usage)
    {
        ArgumentNullException.ThrowIfNull(usage);
        var hints = new List<SizingHint>();
        string B(long? v) => DisplayFormat.Bytes(v);

        if (usage.Databases is { Count: > 0 })
        {
            hints.Add(new(SizingTopic.ClusterStorage, "Cluster storage",
                $"Your databases take {B(usage.UserOnDiskBytes)} on disk (compressed collections plus indexes) for " +
                $"{B(usage.UserDataBytes)} of uncompressed data. Atlas storage also holds the oplog, so size from " +
                "this figure scaled to production data, with headroom."));

            var cap = usage.MongodMemory?.CacheMaxBytes is { } c
                ? $" Locally the cache is capped at {B(c)}, so local mongod memory says little about what Atlas needs."
                : "";
            hints.Add(new(SizingTopic.ClusterMemory, "Cluster memory",
                $"Indexes total {B(usage.UserIndexBytes)}. Pick a tier whose WiredTiger cache (by default about half " +
                "of RAM minus 1 GB) holds all indexes plus the documents you read often." + cap));
        }

        if (usage.Mongot is { } m)
        {
            if (m.IndexSizeBytes is { } size)
            {
                hints.Add(new(SizingTopic.SearchStorage, "Search node storage",
                    $"Search indexes take {B(size)}. Changing an index definition builds a full new copy before " +
                    $"switching over, so allow at least {B(size * 2)} on search nodes, scaled to production data."));
            }
            if (m.Memory.ResidentBytes is { } rss)
            {
                var heap = m.Memory.HeapMaxBytes is { } max ? $" with a {B(max)} heap limit" : "";
                var files = m.IndexSizeBytes is { } idx ? $" Enough spare RAM to hold the index files ({B(idx)}) keeps queries off disk." : "";
                hints.Add(new(SizingTopic.SearchMemory, "Search node memory",
                    $"mongot uses {B(rss)} resident{heap}. Lucene reads index files through the operating system's " +
                    "page cache, so search nodes need RAM beyond the heap." + files));
            }
        }
        return hints;
    }
}
