using DbOversight.Core.Health;
using DbOversight.Core.Metrics;
using DbOversight.Core.Ports;
using Microsoft.Extensions.Time.Testing;
using MongoDB.Bson;

namespace DbOversight.Core.Tests.Health;

public class DatabaseHealthMonitorTests
{
    private static readonly DateTimeOffset T0 = new(2026, 12, 21, 0, 0, 0, TimeSpan.Zero);

    private readonly FakeTimeProvider _clock = new(T0);
    private readonly FakeMongoAdmin _mongo = new();
    private readonly InMemoryMetricHistory _history;
    private readonly DatabaseHealthMonitor _monitor;

    public DatabaseHealthMonitorTests()
    {
        _history = new InMemoryMetricHistory(TimeSpan.FromHours(1), _clock);
        _monitor = new DatabaseHealthMonitor(_mongo, _history, _clock);
    }

    /// <summary>The shape a live 9.0.9 server returns, cut down to the fields read.</summary>
    private static BsonDocument Status(long finds, long examined, long returned) => BsonDocument.Parse($$"""
        { uptime: 1035.0, connections: { current: 51, available: 7949 }, globalLock: { currentQueue: { total: 2, readers: 2, writers: 0 } },
          wiredTiger: { cache: { "bytes currently in the cache": 100, "bytes read into cache": {{examined}}, "application thread time evicting (usecs)": {{examined}}, "maximum bytes configured": 1000 } },
          metrics: { queryExecutor: { scannedObjects: {{examined}} }, document: { returned: {{returned}} },
            commands: { find: { failed: 0, total: {{finds}} }, insert: { total: 5 }, hello: { total: 9999 }, getMore: { total: 777 } } } }
        """);

    private double[] Values(string series) => _history.Query(series, T0).Select(p => p.Value).ToArray();

    [Fact]
    public async Task Records_the_current_figures()
    {
        _mongo.ServerStatus = Status(10, 0, 0);
        await _monitor.CollectOnceAsync(default);

        var health = _monitor.Latest!;
        Assert.True(health.IsUp);
        Assert.Equal(51, health.Counters!.Connections);
        Assert.Equal(TimeSpan.FromSeconds(1035), health.Counters.Uptime);
        Assert.Equal(15, health.Counters.Commands);
        Assert.Equal(1000, health.Counters.CacheMaxBytes);
        Assert.Equal([1], Values(MetricNames.MongodUp));
        Assert.Equal([51], Values(MetricNames.MongodConnections));
        Assert.Equal([100], Values(MetricNames.MongodCacheUsedBytes));
        Assert.Equal([2], Values(MetricNames.MongodQueued));
        Assert.Empty(Values(MetricNames.MongodCommandsPerSecond));
    }

    [Fact]
    public async Task Turns_totals_into_rates_from_the_second_reading()
    {
        _mongo.ServerStatus = Status(10, 1000, 100);
        await _monitor.CollectOnceAsync(default);
        _clock.Advance(TimeSpan.FromSeconds(10));
        _mongo.ServerStatus = Status(60, 6000, 110);
        await _monitor.CollectOnceAsync(default);

        Assert.Equal([5], Values(MetricNames.MongodCommandsPerSecond));
        Assert.Equal([500], Values(MetricNames.MongodDocsExaminedPerSecond));
        Assert.Equal([1], Values(MetricNames.MongodDocsReturnedPerSecond));
        Assert.Equal([500], Values(MetricNames.MongodCacheReadBytesPerSecond));
        Assert.Equal([500], Values(MetricNames.MongodCacheStallMicrosPerSecond));
        Assert.Equal(5, _monitor.Latest!.CommandsPerSecond);
    }

    [Fact]
    public async Task Says_when_mongod_does_not_answer_and_recovers()
    {
        _mongo.Failure = new MongoAdminException(MongoAdminFailure.Unreachable, "refused");
        await _monitor.CollectOnceAsync(default);

        Assert.False(_monitor.Latest!.IsUp);
        Assert.Equal("refused", _monitor.Latest.Error);

        _mongo.Failure = null;
        _mongo.ServerStatus = Status(1, 1, 1);
        await _monitor.CollectOnceAsync(default);

        Assert.True(_monitor.Latest.IsUp);
        Assert.Equal([0, 1], Values(MetricNames.MongodUp));
    }

    [Fact]
    public async Task A_server_that_reports_less_is_still_up()
    {
        _mongo.ServerStatus = new BsonDocument();
        await _monitor.CollectOnceAsync(default);

        Assert.True(_monitor.Latest!.IsUp);
        Assert.Null(_monitor.Latest.Counters!.Commands);
        Assert.Empty(Values(MetricNames.MongodConnections));
    }
}
