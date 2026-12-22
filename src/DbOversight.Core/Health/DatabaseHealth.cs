using DbOversight.Core.Resources;
using MongoDB.Bson;

namespace DbOversight.Core.Health;

/// <summary>
/// The parts of serverStatus that show how busy mongod is. Counters are totals since mongod started. A field the
/// server does not report is null.
/// </summary>
/// <param name="Commands">Reads and writes run. Commands such as hello, ping and getMore are not counted.</param>
/// <param name="CacheReadBytes">Data brought into the cache from disk.</param>
/// <param name="CacheStallMicros">Time operations spent clearing cache space for themselves, across all of them.</param>
/// <param name="Queued">Operations waiting for a lock right now.</param>
public sealed record MongodCounters(
    TimeSpan? Uptime, long? Connections, long? Commands, long? DocsExamined, long? DocsReturned,
    long? CacheUsedBytes, long? CacheMaxBytes, long? CacheReadBytes, long? CacheStallMicros, long? Queued)
{
    private static readonly string[] CountedCommands =
        ["find", "aggregate", "count", "distinct", "insert", "update", "delete", "findAndModify"];

    public static MongodCounters FromServerStatus(BsonDocument status)
    {
        ArgumentNullException.ThrowIfNull(status);
        long? Get(params string[] path) => MongodMemoryReader.Number(status, path);

        var commands = CountedCommands.Select(c => Get("metrics", "commands", c, "total")).Where(v => v is not null).ToList();
        var memory = MongodMemoryReader.FromServerStatus(status);
        return new MongodCounters(
            Get("uptime") is { } s ? TimeSpan.FromSeconds(s) : null,
            Get("connections", "current"),
            commands.Count == 0 ? null : commands.Sum(),
            Get("metrics", "queryExecutor", "scannedObjects"),
            Get("metrics", "document", "returned"),
            memory.CacheUsedBytes,
            memory.CacheMaxBytes,
            Get("wiredTiger", "cache", "bytes read into cache"),
            Get("wiredTiger", "cache", "application thread time evicting (usecs)"),
            Get("globalLock", "currentQueue", "total"));
    }
}

/// <summary>The latest reading. <see cref="Counters"/> is null and <see cref="Error"/> set when mongod did not answer.</summary>
public sealed record DatabaseHealth(DateTimeOffset At, MongodCounters? Counters, double? CommandsPerSecond, string? Error)
{
    public bool IsUp => Counters is not null;
}
