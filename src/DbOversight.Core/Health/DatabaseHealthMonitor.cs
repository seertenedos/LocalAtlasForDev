using DbOversight.Core.Metrics;
using DbOversight.Core.Ports;

namespace DbOversight.Core.Health;

/// <summary>One pass reads serverStatus, turns its counters into rates and records them for the Overview's charts.</summary>
public sealed class DatabaseHealthMonitor(IMongoAdmin mongo, IMetricHistory history, TimeProvider clock)
{
    private readonly CounterRateTracker _rates = new();
    private volatile DatabaseHealth? _latest;

    public DatabaseHealth? Latest => _latest;

    public async Task CollectOnceAsync(CancellationToken ct)
    {
        MongodCounters counters;
        try
        {
            counters = MongodCounters.FromServerStatus(await mongo.GetServerStatusAsync(ct));
        }
        catch (Exception e) when (!ct.IsCancellationRequested)
        {
            history.Record(MetricNames.MongodUp, 0);
            _latest = new DatabaseHealth(clock.GetUtcNow(), null, null, e.Message);
            return;
        }

        var now = clock.GetUtcNow();
        var batch = new Dictionary<string, double> { [MetricNames.MongodUp] = 1 };
        void Add(string series, double? value)
        {
            if (value is { } v) batch[series] = v;
        }
        double? Rate(string series, long? total) => total is { } t ? _rates.Observe(series, now, t) : null;

        var commands = Rate(MetricNames.MongodCommandsPerSecond, counters.Commands);
        Add(MetricNames.MongodCommandsPerSecond, commands);
        Add(MetricNames.MongodDocsExaminedPerSecond, Rate(MetricNames.MongodDocsExaminedPerSecond, counters.DocsExamined));
        Add(MetricNames.MongodDocsReturnedPerSecond, Rate(MetricNames.MongodDocsReturnedPerSecond, counters.DocsReturned));
        Add(MetricNames.MongodConnections, counters.Connections);
        Add(MetricNames.MongodCacheUsedBytes, counters.CacheUsedBytes);
        Add(MetricNames.MongodCacheReadBytesPerSecond, Rate(MetricNames.MongodCacheReadBytesPerSecond, counters.CacheReadBytes));
        Add(MetricNames.MongodCacheStallMicrosPerSecond, Rate(MetricNames.MongodCacheStallMicrosPerSecond, counters.CacheStallMicros));
        Add(MetricNames.MongodQueued, counters.Queued);
        history.RecordBatch(batch);
        _latest = new DatabaseHealth(now, counters, commands, null);
    }
}
