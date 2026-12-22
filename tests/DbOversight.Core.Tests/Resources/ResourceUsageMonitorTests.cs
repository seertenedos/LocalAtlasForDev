using DbOversight.Core.Metrics;
using DbOversight.Core.Models;
using DbOversight.Core.Ports;
using DbOversight.Core.Resources;
using Microsoft.Extensions.Time.Testing;
using MongoDB.Bson;

namespace DbOversight.Core.Tests.Resources;

public class ResourceUsageMonitorTests
{
    private static readonly DateTimeOffset T0 = new(2026, 12, 21, 0, 0, 0, TimeSpan.Zero);

    internal sealed class FakeMongot : IMongotClient
    {
        public IReadOnlyList<MetricSample> Samples = [];
        public Exception? Failure;
        public Task<MongotReadiness> GetReadinessAsync(CancellationToken ct) => Task.FromResult(MongotReadiness.Ready);
        public Task<IReadOnlyList<MetricSample>> GetMetricsAsync(CancellationToken ct)
            => Failure is not null ? throw Failure : Task.FromResult(Samples);
    }

    private static (ResourceUsageMonitor m, FakeMongoAdmin a, FakeMongot t, InMemoryMetricHistory h) Make()
    {
        var clock = new FakeTimeProvider(T0);
        var history = new InMemoryMetricHistory(TimeSpan.FromHours(1), clock);
        var admin = new FakeMongoAdmin();
        var mongot = new FakeMongot();
        return (new ResourceUsageMonitor(admin, mongot, history, clock), admin, mongot, history);
    }

    private static void Seed(FakeMongoAdmin a, FakeMongot t)
    {
        a.ServerStatus = BsonDocument.Parse("""
            { mem: { resident: 200 }, wiredTiger: { cache: { "bytes currently in the cache": 100, "maximum bytes configured": 1000 } } }
            """);
        a.Collections["shop"] = [];
        a.Collections["admin"] = [];
        a.Collections["__mdb_internal_search"] = [];
        a.DbStats["shop"] = BsonDocument.Parse("{ objects: 10, dataSize: 5000, storageSize: 3000, indexSize: 1000 }");
        a.DbStats["admin"] = BsonDocument.Parse("{ objects: 1, dataSize: 99, storageSize: 99, indexSize: 99 }");
        t.Samples =
        [
            new("mongot_system_process_residentMemory_bytes", new Dictionary<string, string>(), 700),
            new("mongot_index_stats_indexSizeBytes",
                new Dictionary<string, string> { ["indexId_logString"] = "a", ["generationId_logString"] = "a-f6-u0-a0" }, 400),
        ];
    }

    private static double Last(IMetricHistory h, string s) => h.Query(s, T0.AddYears(-1)).Last().Value;

    [Fact]
    public async Task Collects_both_sides_and_counts_only_user_databases()
    {
        var (m, a, t, _) = Make();
        Seed(a, t);

        await m.CollectOnceAsync(default);
        var u = m.Latest!;

        Assert.Equal(T0, u.At);
        Assert.Equal(200L * 1024 * 1024, u.MongodMemory!.ResidentBytes);
        Assert.Equal(["shop"], u.Databases!.Select(d => d.Name));
        Assert.Equal(5000, u.UserDataBytes);
        Assert.Equal(4000, u.UserOnDiskBytes);
        Assert.Equal(1000, u.UserIndexBytes);
        Assert.Equal(700, u.Mongot!.Memory.ResidentBytes);
        Assert.Equal(400, u.Mongot.IndexFilesBytes);
        Assert.Empty(u.Problems);
    }

    [Fact]
    public async Task Records_history_series_for_the_charts()
    {
        var (m, a, t, h) = Make();
        Seed(a, t);

        await m.CollectOnceAsync(default);

        Assert.Equal(200.0 * 1024 * 1024, Last(h, ResourceSeries.MongodResidentBytes));
        Assert.Equal(700, Last(h, ResourceSeries.MongotResidentBytes));
        Assert.Equal(4000, Last(h, ResourceSeries.MongodOnDiskBytes));
        Assert.Equal(400, Last(h, ResourceSeries.MongotIndexBytes));
    }

    [Fact]
    public async Task Mongod_failure_still_reports_mongot_and_says_why()
    {
        var (m, a, t, h) = Make();
        Seed(a, t);
        a.Failure = new MongoAdminException(MongoAdminFailure.Unreachable, "no route");

        await m.CollectOnceAsync(default);
        var u = m.Latest!;

        Assert.Null(u.MongodMemory);
        Assert.Null(u.Databases);
        Assert.Null(u.UserOnDiskBytes);
        Assert.Equal(700, u.Mongot!.Memory.ResidentBytes);
        Assert.Contains(u.Problems, p => p.Contains("MongoDB") && p.Contains("no route"));
        Assert.Empty(h.Query(ResourceSeries.MongodResidentBytes, T0.AddYears(-1)));
    }

    [Fact]
    public async Task One_database_failing_keeps_memory_and_the_other_databases()
    {
        var (m, a, t, _) = Make();
        Seed(a, t);
        a.Collections["gone"] = [];
        a.DbStatsFailures["gone"] = new MongoAdminException(MongoAdminFailure.CommandFailed, "ns not found");

        await m.CollectOnceAsync(default);
        var u = m.Latest!;

        Assert.NotNull(u.MongodMemory!.ResidentBytes);
        Assert.Equal(["shop"], u.Databases!.Select(d => d.Name));
        Assert.Contains(u.Problems, p => p.Contains("gone") && p.Contains("ns not found"));
    }

    [Fact]
    public async Task Mongot_failure_still_reports_mongod_and_says_why()
    {
        var (m, a, t, _) = Make();
        Seed(a, t);
        t.Failure = new HttpRequestException("refused");

        await m.CollectOnceAsync(default);
        var u = m.Latest!;

        Assert.Null(u.Mongot);
        Assert.Equal(4000, u.UserOnDiskBytes);
        Assert.Contains(u.Problems, p => p.Contains("search") && p.Contains("refused"));
    }

    [Fact]
    public async Task Cancellation_is_not_swallowed()
    {
        var (m, a, t, _) = Make();
        Seed(a, t);
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        a.Failure = new OperationCanceledException(cts.Token);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => m.CollectOnceAsync(cts.Token));
    }
}
