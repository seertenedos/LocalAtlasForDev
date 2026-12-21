using LocalAtlas.Core.Ports;
using LocalAtlas.Core.Queries;
using Microsoft.Extensions.Time.Testing;

namespace LocalAtlas.Core.Tests.Queries;

public class SlowQueryMonitorTests
{
    private sealed class FakeSource : IQueryProfileSource
    {
        public List<string> Entries { get; } = [];
        public List<DateTimeOffset?> AfterArguments { get; } = [];
        public Exception? Failure { get; set; }

        public Task<IReadOnlyList<string>> ReadEntriesAsync(DateTimeOffset? after, CancellationToken ct)
        {
            AfterArguments.Add(after);
            if (Failure is not null) throw Failure;
            return Task.FromResult<IReadOnlyList<string>>(Entries.ToList());
        }
    }

    private static string Entry(string iso, string filter = """{"a":1}""") =>
        """{"op":"query","ns":"shop.orders","command":{"find":"orders","filter":""" + filter +
        """},"docsExamined":100,"nreturned":1,"planSummary":"COLLSCAN","ts":{"$date":" """.TrimEnd() + iso + "\"}}";

    private readonly FakeSource _source = new();
    private readonly SlowQueryLog _log = new();
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 21, 6, 0, 0, TimeSpan.Zero));

    private SlowQueryMonitor Monitor() => new(_source, _log, _time);

    [Fact]
    public async Task Poll_adds_profiler_entries_to_the_log()
    {
        _source.Entries.Add(Entry("2026-12-21T05:00:00.000Z"));
        _source.Entries.Add("""{"op":"insert","ns":"shop.orders","command":{"insert":"orders"}}""");

        var monitor = Monitor();
        await monitor.PollAsync(CancellationToken.None);

        Assert.Single(_log.Snapshot().Queries);
        Assert.Equal(_time.GetUtcNow(), monitor.Status.LastSuccess);
        Assert.Null(monitor.Status.LastError);
    }

    [Fact]
    public async Task Each_poll_asks_only_for_entries_after_the_newest_one_seen()
    {
        _source.Entries.Add(Entry("2026-12-21T05:00:01.000Z"));
        _source.Entries.Add(Entry("2026-12-21T05:00:03.500Z"));
        _source.Entries.Add(Entry("2026-12-21T05:00:02.000Z"));

        var monitor = Monitor();
        await monitor.PollAsync(CancellationToken.None);
        _source.Entries.Clear();
        await monitor.PollAsync(CancellationToken.None);

        Assert.Equal([null, new DateTimeOffset(2026, 12, 21, 5, 0, 3, 500, TimeSpan.Zero)], _source.AfterArguments);
    }

    [Fact]
    public async Task The_watermark_moves_past_entries_that_are_not_queries()
    {
        _source.Entries.Add("""{"op":"insert","ns":"shop.orders","command":{"insert":"orders"},"ts":{"$date":"2026-12-21T05:00:09.000Z"}}""");

        var monitor = Monitor();
        await monitor.PollAsync(CancellationToken.None);
        await monitor.PollAsync(CancellationToken.None);

        Assert.Equal(new DateTimeOffset(2026, 12, 21, 5, 0, 9, TimeSpan.Zero), _source.AfterArguments[1]);
    }

    [Fact]
    public async Task A_failed_poll_is_reported_and_does_not_throw()
    {
        _source.Failure = new TimeoutException("server selection timed out");

        var monitor = Monitor();
        await monitor.PollAsync(CancellationToken.None);

        Assert.Equal("server selection timed out", monitor.Status.LastError);
        Assert.Null(monitor.Status.LastSuccess);
    }

    [Fact]
    public async Task A_later_success_clears_the_error()
    {
        _source.Failure = new TimeoutException("down");
        var monitor = Monitor();
        await monitor.PollAsync(CancellationToken.None);
        _source.Failure = null;
        await monitor.PollAsync(CancellationToken.None);

        Assert.Null(monitor.Status.LastError);
        Assert.NotNull(monitor.Status.LastSuccess);
    }

    [Fact]
    public async Task Cancellation_is_not_swallowed()
    {
        _source.Failure = new OperationCanceledException();

        await Assert.ThrowsAsync<OperationCanceledException>(() => Monitor().PollAsync(CancellationToken.None));
    }
}
