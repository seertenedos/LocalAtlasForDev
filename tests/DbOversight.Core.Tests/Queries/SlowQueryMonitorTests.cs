using DbOversight.Core.Ports;
using DbOversight.Core.Queries;
using Microsoft.Extensions.Time.Testing;

namespace DbOversight.Core.Tests.Queries;

public class SlowQueryMonitorTests
{
    private static string Entry(string iso, string filter = """{"a":1}""", string ns = "shop.orders", long docs = 100) =>
        """{"op":"query","ns":"NS","command":{"find":"orders","filter":FILTER},"docsExamined":DOCS,"nreturned":1,"planSummary":"COLLSCAN","ts":{"$date":"ISO"}}"""
            .Replace("NS", ns).Replace("FILTER", filter).Replace("DOCS", docs.ToString()).Replace("ISO", iso);

    private readonly FakeMongoAdmin _admin = new();
    private readonly SlowQueryLog _log = new();
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 21, 6, 0, 0, TimeSpan.Zero));

    private SlowQueryMonitor Monitor(int batchSize = 1000) => new(_admin, _log, _time, batchSize);

    [Fact]
    public async Task Poll_adds_profiler_entries_to_the_log()
    {
        _admin.AddProfile("shop",
            Entry("2026-12-21T05:00:00.000Z"),
            """{"op":"insert","ns":"shop.orders","command":{"insert":"orders"},"ts":{"$date":"2026-12-21T05:00:01.000Z"}}""");

        var monitor = Monitor();
        await monitor.PollAsync(CancellationToken.None);

        Assert.Single(_log.Snapshot().Queries);
        Assert.Equal(_time.GetUtcNow(), monitor.Status.LastSuccess);
        Assert.Null(monitor.Status.LastError);
    }

    [Fact]
    public async Task Real_profiler_documents_survive_the_trip_through_bson()
    {
        _admin.AddProfile("shop", ProfileFixtures.Raw("query", "$regularExpression"), ProfileFixtures.Raw("query", "\"sort\":{\"createdAt\":-1}"));

        await Monitor().PollAsync(CancellationToken.None);

        var shapes = _log.Snapshot().Queries.Select(q => q.Shape.Summary).Order().ToList();
        Assert.Equal(["""find {"customerId":"?","total":{"$gt":"?"}} sort {"createdAt":-1}""", """find {"name":{"$regex":"?"}}"""], shapes);
        Assert.Equal(new DateTimeOffset(2026, 12, 21, 4, 50, 49, 438, TimeSpan.Zero), _log.Snapshot().Queries.Max(q => q.LastSeen));
    }

    [Fact]
    public async Task Every_user_database_is_read_and_system_databases_are_not()
    {
        _admin.AddProfile("shop", Entry("2026-12-21T05:00:00.000Z"));
        _admin.AddProfile("crm", Entry("2026-12-21T05:00:00.000Z", """{"b":1}""", ns: "crm.people"));
        // mongot keeps its own database, __mdb_internal_search. Names that start with "__" are not the user's.
        foreach (var system in new[] { "admin", "local", "config", "__mdb_internal_search" }) _admin.Collections[system] = [];

        await Monitor().PollAsync(CancellationToken.None);

        Assert.Equal(["crm", "shop"], _admin.ProfileReads.Select(r => r.Database).Order());
        Assert.Equal(2, _log.Snapshot().Queries.Count);
    }

    [Fact]
    public async Task The_next_poll_reads_from_the_newest_time_seen_in_that_database()
    {
        _admin.AddProfile("shop", Entry("2026-12-21T05:00:01.000Z"), Entry("2026-12-21T05:00:03.500Z"));

        var monitor = Monitor();
        await monitor.PollAsync(CancellationToken.None);
        await monitor.PollAsync(CancellationToken.None);

        Assert.Equal([null, new DateTimeOffset(2026, 12, 21, 5, 0, 3, 500, TimeSpan.Zero)], _admin.ProfileReads.Select(r => r.From));
    }

    [Fact]
    public async Task An_entry_read_again_at_the_boundary_is_counted_once()
    {
        _admin.AddProfile("shop", Entry("2026-12-21T05:00:01.000Z"));

        var monitor = Monitor();
        await monitor.PollAsync(CancellationToken.None);
        await monitor.PollAsync(CancellationToken.None);
        await monitor.PollAsync(CancellationToken.None);

        Assert.Equal(1, Assert.Single(_log.Snapshot().Queries).Executions);
    }

    [Fact]
    public async Task A_new_entry_that_shares_the_boundary_millisecond_is_still_counted()
    {
        _admin.AddProfile("shop", Entry("2026-12-21T05:00:01.000Z", docs: 100));
        var monitor = Monitor();
        await monitor.PollAsync(CancellationToken.None);
        _admin.AddProfile("shop", Entry("2026-12-21T05:00:01.000Z", docs: 200));
        await monitor.PollAsync(CancellationToken.None);

        var stats = Assert.Single(_log.Snapshot().Queries);
        Assert.Equal(2, stats.Executions);
        Assert.Equal(300, stats.DocsExamined);
    }

    [Fact]
    public async Task A_backlog_larger_than_one_batch_is_drained_in_the_same_poll()
    {
        for (var second = 0; second < 7; second++)
            _admin.AddProfile("shop", Entry($"2026-12-21T05:00:0{second}.000Z"));

        await Monitor(batchSize: 3).PollAsync(CancellationToken.None);

        Assert.Equal(7, Assert.Single(_log.Snapshot().Queries).Executions);
    }

    [Fact]
    public async Task A_failed_poll_is_reported_and_does_not_throw()
    {
        _admin.Failure = new MongoAdminException(MongoAdminFailure.Unreachable, "server selection timed out");

        var monitor = Monitor();
        await monitor.PollAsync(CancellationToken.None);

        Assert.Equal("server selection timed out", monitor.Status.LastError);
        Assert.Null(monitor.Status.LastSuccess);
    }

    [Fact]
    public async Task A_later_success_clears_the_error()
    {
        _admin.Failure = new MongoAdminException(MongoAdminFailure.Unreachable, "down");
        var monitor = Monitor();
        await monitor.PollAsync(CancellationToken.None);
        _admin.Failure = null;
        await monitor.PollAsync(CancellationToken.None);

        Assert.Null(monitor.Status.LastError);
        Assert.NotNull(monitor.Status.LastSuccess);
    }

    [Fact]
    public async Task Cancellation_is_not_swallowed()
    {
        _admin.Failure = new OperationCanceledException();

        await Assert.ThrowsAsync<OperationCanceledException>(() => Monitor().PollAsync(CancellationToken.None));
    }

    [Fact]
    public async Task Clear_empties_the_log_but_does_not_read_old_entries_again()
    {
        _admin.AddProfile("shop", Entry("2026-12-21T05:00:01.000Z"));
        var monitor = Monitor();
        await monitor.PollAsync(CancellationToken.None);

        monitor.Clear();
        await monitor.PollAsync(CancellationToken.None);

        Assert.Empty(_log.Snapshot().Queries);
    }
}
