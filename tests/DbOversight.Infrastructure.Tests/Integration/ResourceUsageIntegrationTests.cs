using DbOversight.Core.Metrics;
using DbOversight.Core.Models;
using DbOversight.Core.Ports;
using DbOversight.Core.Resources;
using DbOversight.Infrastructure.Mongo;
using MongoDB.Bson;

namespace DbOversight.Infrastructure.Tests.Integration;

[Collection(AtlasLocalCollection.Name)]
public class ResourceUsageIntegrationTests(AtlasLocalFixture fx)
{
    private sealed class NoMongot : IMongotClient
    {
        public Task<MongotReadiness> GetReadinessAsync(CancellationToken ct) => Task.FromResult(MongotReadiness.Unreachable);
        public Task<IReadOnlyList<MetricSample>> GetMetricsAsync(CancellationToken ct) => throw new HttpRequestException("not exposed by the fixture");
    }

    [IntegrationFact]
    public async Task Reads_mongod_memory_and_user_database_sizes_from_a_real_server()
    {
        await fx.Client.GetDatabase("it_resources").GetCollection<BsonDocument>("items")
            .InsertManyAsync(Enumerable.Range(0, 500).Select(i => new BsonDocument { ["n"] = i, ["text"] = new string('x', 200) }));
        var monitor = new ResourceUsageMonitor(new MongoAdmin(fx.Client, fx.Options), new NoMongot(),
            new InMemoryMetricHistory(TimeSpan.FromHours(1), TimeProvider.System), TimeProvider.System);

        await monitor.CollectOnceAsync(CancellationToken.None);
        var u = monitor.Latest!;

        Assert.True(u.MongodMemory!.ResidentBytes > 0);
        Assert.True(u.MongodMemory.CacheMaxBytes > 0);
        Assert.NotNull(u.MongodMemory.CacheUsedBytes);
        var db = Assert.Single(u.Databases!, d => d.Name == "it_resources");
        Assert.True(db.Documents >= 500);
        Assert.True(db.DataBytes > 500 * 200);
        Assert.True(db.StorageBytes > 0 && db.IndexBytes > 0);
        Assert.DoesNotContain(u.Databases!, d => d.Name is "admin" or "local" or "config");
        Assert.Contains(u.Problems, p => p.Contains("search"));
    }
}
