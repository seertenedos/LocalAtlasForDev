using DbOversight.Core.Metrics;
using DbOversight.Core.Resources;
using MongoDB.Bson;

namespace DbOversight.Core.Tests.Resources;

public class ResourceReadersTests
{
    private static MetricSample S(string n, double v, params (string, string)[] labels)
        => new(n, labels.ToDictionary(l => l.Item1, l => l.Item2), v);

    // Shapes copied from a live atlas-local 9.0.9 serverStatus (mem.resident is MiB).
    [Fact]
    public void Mongod_memory_reads_resident_mib_and_wiredtiger_cache()
    {
        var status = BsonDocument.Parse("""
            { mem: { bits: 64, resident: 217, virtual: 4307 },
              wiredTiger: { cache: { "bytes currently in the cache": 12602572, "maximum bytes configured": NumberLong("536870912") } } }
            """);

        var m = MongodMemoryReader.FromServerStatus(status);

        Assert.Equal(217L * 1024 * 1024, m.ResidentBytes);
        Assert.Equal(12602572, m.CacheUsedBytes);
        Assert.Equal(536870912, m.CacheMaxBytes);
    }

    [Fact]
    public void Mongod_memory_tolerates_missing_sections()
    {
        var m = MongodMemoryReader.FromServerStatus(new BsonDocument());
        Assert.Null(m.ResidentBytes);
        Assert.Null(m.CacheUsedBytes);
        Assert.Null(m.CacheMaxBytes);
    }

    [Fact]
    public void Database_size_reads_dbstats()
    {
        var stats = BsonDocument.Parse("""
            { db: "shop", objects: NumberLong(20000), dataSize: 2137780, storageSize: 4096, indexSize: 8192, totalSize: 12288 }
            """);

        var d = DatabaseSizeReader.FromDbStats("shop", stats);

        Assert.Equal(new DatabaseSize("shop", 20000, 2137780, 4096, 8192), d);
        Assert.Equal(12288, d.OnDiskBytes);
    }

    [Fact]
    public void Database_size_treats_missing_fields_as_zero()
    {
        var d = DatabaseSizeReader.FromDbStats("x", new BsonDocument("dataSize", 1.5e3));
        Assert.Equal(new DatabaseSize("x", 0, 1500, 0, 0), d);
    }

    // Names and labels as mongot 1.80 prints them (every name carries the mongot_ prefix).
    [Fact]
    public void Mongot_resources_read_rss_heap_and_index_sizes()
    {
        IReadOnlyList<MetricSample> samples =
        [
            S("mongot_system_process_residentMemory_bytes", 683040768),
            S("mongot_jvm_memory_used_bytes", 201326592, ("area", "heap"), ("id", "G1 Eden Space")),
            S("mongot_jvm_memory_used_bytes", 69687648, ("area", "heap"), ("id", "G1 Old Gen")),
            S("mongot_jvm_memory_used_bytes", 53272288, ("area", "nonheap"), ("id", "Metaspace")),
            S("mongot_jvm_memory_max_bytes", -1, ("area", "heap"), ("id", "G1 Eden Space")),
            S("mongot_jvm_memory_max_bytes", 536870912, ("area", "heap"), ("id", "G1 Old Gen")),
            S("mongot_jvm_memory_max_bytes", -1, ("area", "nonheap"), ("id", "Metaspace")),
            S("mongot_index_stats_indexSizeBytes", 1000, ("indexId_logString", "a"), ("generationId_logString", "a-f6-u0-a0")),
            S("mongot_index_stats_indexSizeBytes", 500, ("indexId_logString", "a"), ("generationId_logString", "a-f6-u1-a0")),
            S("mongot_index_stats_indexSizeBytes", 300, ("indexId_logString", "b"), ("generationId_logString", "b-f6-u0-a0")),
            S("mongot_index_stats_numLuceneDocs", 20000, ("indexId_logString", "a"), ("generationId_logString", "a-f6-u1-a0")),
            S("mongot_index_stats_numLuceneDocs", 7, ("indexId_logString", "b"), ("generationId_logString", "b-f6-u0-a0")),
        ];

        var r = MongotResourceReader.FromSamples(samples);

        Assert.Equal(683040768, r.Memory.ResidentBytes);
        Assert.Equal(201326592L + 69687648, r.Memory.HeapUsedBytes);
        Assert.Equal(536870912, r.Memory.HeapMaxBytes);
        Assert.Equal(53272288, r.Memory.NonHeapUsedBytes);
        // On disk now counts every generation (a staged rebuild holds a second copy); the sizing figure is the newest per index.
        Assert.Equal(1800, r.IndexFilesBytes);
        Assert.Equal(800, r.IndexSizeBytes);
        Assert.Equal(2, r.IndexCount);
        Assert.Equal(20007, r.IndexedDocuments);
    }

    [Fact]
    public void Mongot_resources_also_accept_names_without_the_prefix()
    {
        var r = MongotResourceReader.FromSamples(
        [
            S("system_process_residentMemory_bytes", 10),
            S("jvm_memory_used_bytes", 4, ("area", "heap")),
        ]);
        Assert.Equal(10, r.Memory.ResidentBytes);
        Assert.Equal(4, r.Memory.HeapUsedBytes);
    }

    [Fact]
    public void Mongot_resources_are_null_when_not_reported()
    {
        var r = MongotResourceReader.FromSamples([]);
        Assert.Null(r.Memory.ResidentBytes);
        Assert.Null(r.Memory.HeapUsedBytes);
        Assert.Null(r.Memory.HeapMaxBytes);
        Assert.Null(r.Memory.NonHeapUsedBytes);
        Assert.Null(r.IndexFilesBytes);
        Assert.Null(r.IndexSizeBytes);
        Assert.Equal(0, r.IndexCount);
        Assert.Null(r.IndexedDocuments);
    }

    [Fact]
    public void Reads_a_real_mongot_1_80_capture()
    {
        var text = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", "mongot-metrics-1.80.txt"));

        var r = MongotResourceReader.FromSamples(PrometheusTextParser.Parse(text));

        Assert.Equal(859033600, r.Memory.ResidentBytes);
        Assert.Equal(536870912, r.Memory.HeapMaxBytes);
        Assert.Equal(210763776L + 123620368 + 18874368, r.Memory.HeapUsedBytes);
        Assert.NotNull(r.Memory.NonHeapUsedBytes);
        Assert.Equal(3106071, r.IndexSizeBytes);
        Assert.Equal(3106071, r.IndexFilesBytes);
        Assert.Equal(1, r.IndexCount);
        Assert.Equal(50000, r.IndexedDocuments);
    }
}
