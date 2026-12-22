namespace DbOversight.Core.Metrics;

public static class MetricNames
{
    public const string MongotReady = "mongot:ready";
    public const string DiskFreeBytes = "disk:free_bytes";
    public const string DiskUsedPercent = "disk:used_percent";
    public const string MongotPrefix = "mongot:";

    /// <summary>All heap pools added up; mongot itself reports them one by one.</summary>
    public const string MongotHeapUsedBytes = "mongot:heap_used_bytes";
    public const string MongotCpuPercent = "mongot:cpu_percent";
    /// <summary>The search index furthest behind the database.</summary>
    public const string MongotLagMs = "mongot:replication_lag_ms";

    public const string MongodUp = "mongod:up";
    public const string MongodConnections = "mongod:connections";
    public const string MongodCommandsPerSecond = "mongod:commands_per_second";
    public const string MongodDocsExaminedPerSecond = "mongod:docs_examined_per_second";
    public const string MongodDocsReturnedPerSecond = "mongod:docs_returned_per_second";
    public const string MongodCacheUsedBytes = "mongod:cache_used_bytes";
    /// <summary>Data brought into the cache from disk.</summary>
    public const string MongodCacheReadBytesPerSecond = "mongod:cache_read_bytes_per_second";
    /// <summary>Time operations spent clearing cache space for themselves, in microseconds per second.</summary>
    public const string MongodCacheStallMicrosPerSecond = "mongod:cache_stall_micros_per_second";
    public const string MongodQueued = "mongod:queued";
}
