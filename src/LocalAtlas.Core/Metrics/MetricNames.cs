namespace LocalAtlas.Core.Metrics;

public static class MetricNames
{
    public const string MongotReady = "mongot:ready";
    public const string DiskFreeBytes = "disk:free_bytes";
    public const string DiskUsedPercent = "disk:used_percent";
    public const string MongotPrefix = "mongot:";

    /// <summary>All heap pools added up; mongot itself reports them one by one.</summary>
    public const string MongotHeapUsedBytes = "mongot:heap_used_bytes";
    public const string MongotCpuPercent = "mongot:cpu_percent";

    public const string MongodUp = "mongod:up";
    public const string MongodConnections = "mongod:connections";
    public const string MongodCommandsPerSecond = "mongod:commands_per_second";
    public const string MongodDocsExaminedPerSecond = "mongod:docs_examined_per_second";
    public const string MongodDocsReturnedPerSecond = "mongod:docs_returned_per_second";
    public const string MongodCacheUsedBytes = "mongod:cache_used_bytes";
    public const string MongodQueued = "mongod:queued";
}
