using DbOversight.Core.Metrics;
using DbOversight.Core.Search;
using MongoDB.Bson;

namespace DbOversight.Core.Resources;

/// <summary>mongod memory. Resident is the whole process; the WiredTiger cache is the part that holds data and indexes.</summary>
public sealed record MongodMemory(long? ResidentBytes, long? CacheUsedBytes, long? CacheMaxBytes);

/// <summary>One database from dbStats. Data is uncompressed BSON; storage and indexes are what sits on disk.</summary>
public sealed record DatabaseSize(string Name, long Documents, long DataBytes, long StorageBytes, long IndexBytes)
{
    public long OnDiskBytes => StorageBytes + IndexBytes;
}

/// <summary>mongot memory. Resident includes memory-mapped Lucene files the process has touched.</summary>
public sealed record MongotMemory(long? ResidentBytes, long? HeapUsedBytes, long? HeapMaxBytes, long? NonHeapUsedBytes);

/// <summary>
/// What mongot reports about itself. <see cref="IndexFilesBytes"/> counts every index generation on disk now (an update
/// stages a full second copy until it is ready); <see cref="IndexSizeBytes"/> counts only the newest per index, which is
/// the figure to size from.
/// </summary>
public sealed record MongotResources(
    MongotMemory Memory, long? IndexFilesBytes, long? IndexSizeBytes, int IndexCount, long? IndexedDocuments);

public static class MongodMemoryReader
{
    public static MongodMemory FromServerStatus(BsonDocument status)
    {
        ArgumentNullException.ThrowIfNull(status);
        // serverStatus reports mem.resident in MiB.
        var resident = Number(status, "mem", "resident") is { } mib ? mib * 1024 * 1024 : (long?)null;
        return new MongodMemory(
            resident,
            Number(status, "wiredTiger", "cache", "bytes currently in the cache"),
            Number(status, "wiredTiger", "cache", "maximum bytes configured"));
    }

    internal static long? Number(BsonDocument doc, params string[] path)
    {
        BsonValue current = doc;
        foreach (var key in path)
        {
            if (!current.IsBsonDocument || !current.AsBsonDocument.TryGetValue(key, out current))
            {
                return null;
            }
        }
        return current.IsNumeric ? current.ToInt64() : null;
    }
}

public static class DatabaseSizeReader
{
    public static DatabaseSize FromDbStats(string database, BsonDocument stats)
    {
        ArgumentNullException.ThrowIfNull(stats);
        long Get(string field) => MongodMemoryReader.Number(stats, field) ?? 0;
        return new DatabaseSize(database, Get("objects"), Get("dataSize"), Get("storageSize"), Get("indexSize"));
    }
}

public static class MongotResourceReader
{
    private const string Prefix = "mongot_";
    private const string Resident = "system_process_residentMemory_bytes";
    private const string JvmUsed = "jvm_memory_used_bytes";
    private const string JvmMax = "jvm_memory_max_bytes";

    /// <summary>
    /// mongot 1.80 prefixes every name with "mongot_". Memory and the all-generations index total also accept names
    /// without it; the per-index figures come from <see cref="SearchIndexMetrics"/>, which needs the 1.80 names.
    /// </summary>
    public static MongotResources FromSamples(IEnumerable<MetricSample> samples)
    {
        ArgumentNullException.ThrowIfNull(samples);
        var list = samples.Where(s => double.IsFinite(s.Value)).ToList();

        var memory = new MongotMemory(
            Sum(list, Resident, _ => true),
            Sum(list, JvmUsed, s => Area(s) == "heap"),
            // G1 (mongot's collector) reports -1 (no limit) for eden and survivor; the old generation's max is the -Xmx cap.
            Sum(list, JvmMax, s => Area(s) == "heap" && s.Value > 0),
            Sum(list, JvmUsed, s => Area(s) == "nonheap"));

        var allGenerations = Sum(list, StripPrefix(SearchIndexMetrics.SizeMetric), _ => true);
        var perIndex = SearchIndexMetrics.FromSamples(list);
        var newestSizes = perIndex.Values.Where(i => i.SizeBytes is not null).Select(i => (long)i.SizeBytes!.Value).ToList();
        var documents = perIndex.Values.Where(i => i.Documents is not null).Select(i => (long)i.Documents!.Value).ToList();

        return new MongotResources(
            memory,
            allGenerations,
            newestSizes.Count == 0 ? null : newestSizes.Sum(),
            perIndex.Count,
            documents.Count == 0 ? null : documents.Sum());
    }

    private static string? Area(MetricSample s) => s.Labels.GetValueOrDefault("area");

    private static string StripPrefix(string name) =>
        name.StartsWith(Prefix, StringComparison.Ordinal) ? name[Prefix.Length..] : name;

    private static long? Sum(List<MetricSample> samples, string bareName, Func<MetricSample, bool> filter)
    {
        var matching = samples.Where(s => StripPrefix(s.Name) == bareName && filter(s)).ToList();
        return matching.Count == 0 ? null : (long)matching.Sum(s => s.Value);
    }
}
