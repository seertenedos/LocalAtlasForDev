using DbOversight.Core.Indexes;
using DbOversight.Core.Models;
using DbOversight.Core.Ports;
using DbOversight.Core.Setup;
using DbOversight.Infrastructure.Mongo;
using MongoDB.Bson;
using MongoDB.Driver;

namespace DbOversight.Infrastructure.Tests.Integration;

[Collection(AtlasLocalCollection.Name)]
public class MongoAdminIntegrationTests(AtlasLocalFixture fx)
{
    private static readonly CancellationToken Ct = CancellationToken.None;
    private MongoAdmin Admin => new(fx.Client, fx.Options);

    [IntegrationFact]
    public async Task Reads_server_facts()
    {
        await Admin.PingAsync(Ct);
        Assert.StartsWith("9.", await Admin.GetMongodVersionAsync(Ct));
        Assert.True(await Admin.IsReplicaSetInitiatedAsync(Ct));
        var users = await Admin.ListUsersAsync(Ct);
        Assert.Contains("admin", users);
        Assert.Contains("mongotUser", users);
    }

    [IntegrationFact]
    public async Task Wrong_password_is_reported_as_an_authentication_failure()
    {
        var bad = new MongoClient(new MongoOptions { Host = fx.Options.Host, Port = fx.Options.Port, User = "admin", Password = "wrong" }.ToClientSettings());
        var e = await Assert.ThrowsAsync<MongoAdminException>(() => new MongoAdmin(bad, fx.Options).PingAsync(Ct));
        Assert.Contains("Authentication failed", e.Message);
    }

    [IntegrationFact]
    public async Task Profiler_captures_other_clients_but_not_the_app()
    {
        const string db = "it_profile";
        await fx.OtherClient().GetDatabase(db).GetCollection<BsonDocument>("orders").InsertOneAsync(new BsonDocument("n", 1));
        await Admin.ResizeProfileCollectionAsync(db, 2 * 1024 * 1024, Ct);
        await Admin.SetProfilingAsync(db, 2, null, Ct);
        Assert.Equal(2, (await Admin.GetProfilingStatusAsync(db, Ct)).Level);

        var since = DateTimeOffset.UtcNow.AddSeconds(-1);
        await fx.OtherClient().GetDatabase(db).GetCollection<BsonDocument>("orders").Find(new BsonDocument("n", 1)).ToListAsync();
        await fx.Client.GetDatabase(db).GetCollection<BsonDocument>("orders").Find(new BsonDocument("n", 2)).ToListAsync();

        var entries = await Admin.ReadProfileAsync(db, since, 100, Ct);
        Assert.Contains(entries, e => e.GetValue("appName", "").AsString == "SomeDevApp" && e["op"] == "query");
        Assert.DoesNotContain(entries, e => e.GetValue("appName", "").AsString == "DbOversight");

        Assert.Equal(2 * 1024 * 1024, await Admin.GetProfileCollectionSizeAsync(db, Ct));
        Assert.Null(await Admin.GetProfileCollectionSizeAsync("it_never_profiled", Ct));

        var capped = await fx.Client.GetDatabase(db).RunCommandAsync<BsonDocument>(new BsonDocument("collStats", "system.profile"));
        Assert.True(capped["capped"].ToBoolean());
        Assert.Equal(2 * 1024 * 1024, capped["maxSize"].ToInt64());
    }

    [IntegrationFact]
    public async Task A_profile_marker_is_found_until_the_database_is_dropped()
    {
        const string db = "it_marker"; // does not exist yet: a check can start before the tests create it
        await Admin.SetProfilingAsync(db, 2, null, Ct);
        await Admin.WriteProfileMarkerAsync(db, "marker-1", Ct);
        Assert.NotNull(await Admin.FindProfileMarkerAsync(db, "marker-1", Ct));
        Assert.Null(await Admin.FindProfileMarkerAsync(db, "marker-2", Ct));

        await Admin.DropDatabaseAsync(db, Ct);
        Assert.Null(await Admin.FindProfileMarkerAsync(db, "marker-1", Ct));
        Assert.Equal(0, (await Admin.GetProfilingStatusAsync(db, Ct)).Level);
    }

    [IntegrationFact]
    public async Task Lists_regular_collections_only_and_their_indexes()
    {
        const string db = "it_collections";
        var database = fx.OtherClient().GetDatabase(db);
        await database.GetCollection<BsonDocument>("people").InsertOneAsync(new BsonDocument("name", "a"));
        await database.GetCollection<BsonDocument>("people").Indexes.CreateOneAsync(
            new CreateIndexModel<BsonDocument>(new BsonDocument("name", 1)));
        await database.CreateViewAsync<BsonDocument, BsonDocument>("people_view", "people", new EmptyPipelineDefinition<BsonDocument>());
        await Admin.SetProfilingAsync(db, 2, null, Ct);

        var view = Assert.Single(await Admin.ListViewsAsync(db, Ct));
        Assert.Equal(("people_view", "people"), (view.Name, view.On));
        Assert.StartsWith("[", view.PipelineJson);

        Assert.Equal(["people"], await Admin.ListCollectionsAsync(db, Ct));
        Assert.Contains(db, await Admin.ListDatabasesAsync(Ct));
        Assert.Equal(2, (await Admin.ListIndexesAsync(db, "people", Ct)).Count);
        Assert.Equal(2, (await Admin.GetIndexStatsAsync(db, "people", Ct)).Count);
    }

    [IntegrationFact]
    public async Task Stats_and_cache_size()
    {
        var stats = await Admin.GetDbStatsAsync("admin", Ct);
        Assert.True(stats["fsTotalSize"].ToDouble() > 0);

        await Admin.SetCacheSizeAsync(256L * 1024 * 1024, Ct);
        var status = await Admin.GetServerStatusAsync(Ct);
        Assert.Equal(256L * 1024 * 1024, status["wiredTiger"]["cache"]["maximum bytes configured"].ToInt64());
    }

    [IntegrationFact]
    public async Task Creates_hides_and_unhides_an_index()
    {
        const string db = "it_index_changes";
        var orders = fx.OtherClient().GetDatabase(db).GetCollection<BsonDocument>("orders");
        await orders.InsertOneAsync(new BsonDocument { ["customerId"] = 1, ["total"] = 5 });
        IndexKey[] keys = [new("customerId", "1"), new("total", "-1")];
        async Task<IndexInfo> Read() => (await Admin.GetIndexStatsAsync(db, "orders", Ct)).Select(IndexCatalogReader.Parse).Single(i => i.Name == "by_customer");
        async Task<string> Plan()
        {
            var explain = await fx.OtherClient().GetDatabase(db).RunCommandAsync<BsonDocument>(new BsonDocument("explain",
                new BsonDocument { ["find"] = "orders", ["filter"] = new BsonDocument("customerId", 1) }));
            return explain["queryPlanner"]["winningPlan"].ToJson();
        }

        await Admin.CreateIndexAsync(db, "orders", "by_customer", keys, Ct);
        await Admin.CreateIndexAsync(db, "orders", "by_customer", keys, Ct); // The same again is not an error.
        Assert.Equal(keys, (await Read()).Keys);
        Assert.Contains("IXSCAN", await Plan());

        await Admin.SetIndexHiddenAsync(db, "orders", "by_customer", true, Ct);
        Assert.True((await Read()).Hidden);
        Assert.Contains("COLLSCAN", await Plan());
        await Assert.ThrowsAsync<MongoAdminException>(() => Admin.CreateIndexAsync(db, "orders", "by_customer", keys, Ct));

        await Admin.SetIndexHiddenAsync(db, "orders", "by_customer", false, Ct);
        Assert.False((await Read()).Hidden);
        Assert.Contains("IXSCAN", await Plan());

        await Assert.ThrowsAsync<MongoAdminException>(() => Admin.SetIndexHiddenAsync(db, "orders", "nope", true, Ct));
        await Admin.DropDatabaseAsync(db, Ct);
    }

    [IntegrationFact]
    public async Task Query_stats_are_available_on_community_9()
    {
        await fx.OtherClient().GetDatabase("it_qs").GetCollection<BsonDocument>("c").Find(FilterDefinition<BsonDocument>.Empty).ToListAsync();
        Assert.NotNull(await Admin.GetQueryStatsAsync(Ct));
    }

    [IntegrationFact]
    public async Task Setup_sequence_completes_against_the_real_image()
    {
        var options = new SetupOptions { ProbeTimeout = TimeSpan.FromMinutes(3) };
        var probe = new MongoSearchProbe(fx.Client, options);
        // mongot's health port is loopback-only inside the image, so readiness is stubbed here; compose CI checks it for real.
        var sequence = new SetupSequence(Admin, new ReadyMongot(), probe, options, TimeProvider.System);

        var report = await sequence.RunAsync(null, Ct);

        Assert.True(report.AllDone, string.Join("; ", report.Steps.Select(s => $"{s.Name}: {s.State} {s.Error}")));
        Assert.DoesNotContain(options.ProbeDatabase, await Admin.ListDatabasesAsync(Ct));
    }

    private sealed class ReadyMongot : IMongotClient
    {
        public Task<MongotReadiness> GetReadinessAsync(CancellationToken ct) => Task.FromResult(MongotReadiness.Ready);
        public Task<IReadOnlyList<DbOversight.Core.Metrics.MetricSample>> GetMetricsAsync(CancellationToken ct) => throw new NotSupportedException();
    }
}
