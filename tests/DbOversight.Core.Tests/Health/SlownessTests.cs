using DbOversight.Core.Health;
using DbOversight.Core.Metrics;
using DbOversight.Core.Models;
using DbOversight.Core.Queries;
using DbOversight.Core.Setup;
using DbOversight.Core.Tests.Queries;
using Microsoft.Extensions.Time.Testing;

namespace DbOversight.Core.Tests.Health;

public class SlownessTests
{
    private const long CacheMax = 1000;
    private const long HeapMax = 1000;

    // The profile fixtures are stamped 05:00.
    private readonly FakeTimeProvider _clock = new(new DateTimeOffset(2026, 12, 21, 5, 0, 0, TimeSpan.Zero));
    private readonly InMemoryMetricHistory _history;
    private readonly SlowQueryLog _log = new();
    private bool _databaseUp = true;
    private long _cacheUsed = 100;
    private MongotReadiness _search = MongotReadiness.Ready;
    private DiskUsage _disk = new(100, 60);
    private IReadOnlyList<SetupStepResult> _setup = [];
    private string? _profilerError;

    public SlownessTests() => _history = new InMemoryMetricHistory(TimeSpan.FromHours(6), _clock);

    private IReadOnlyList<Problem> Find()
    {
        var now = _clock.GetUtcNow();
        var database = _databaseUp
            ? new DatabaseHealth(now, new MongodCounters(null, 1, 1, 1, 1, _cacheUsed, CacheMax, 0, 0, 0), 0, null)
            : new DatabaseHealth(now, null, null, "refused");
        return Slowness.Find(new SlownessReadings(
            now, database, new MetricsSnapshot(now, _search, DiskAssessment.Evaluate(_disk)), HeapMax,
            _setup, _log.Snapshot(), _profilerError, _history));
    }

    /// <summary>One reading every 10 seconds, the last one now.</summary>
    private void Record(string series, params double[] values)
    {
        foreach (var value in values)
        {
            _clock.Advance(TimeSpan.FromSeconds(10));
            _history.Record(series, value);
        }
    }

    private static double[] Times(int count, double value) => Enumerable.Repeat(value, count).ToArray();

    [Fact]
    public void Nothing_when_all_is_well()
    {
        _setup = [new(SetupSteps.Connect, StepState.Done)];
        _log.Add(ProfileFixtures.Find("""{"a":1}""", plan: "IXSCAN { a: 1 }"));
        Record(MetricNames.MongodQueued, Times(12, 0));
        Record(MetricNames.MongotLagMs, Times(12, 900));
        Record(MetricNames.MongotHeapUsedBytes, Times(30, 500));
        Assert.Empty(Find());
    }

    [Fact]
    public void Nothing_before_the_first_readings() =>
        Assert.Empty(Slowness.Find(new SlownessReadings(_clock.GetUtcNow(), null, null, null, [], _log.Snapshot(), null, _history)));

    [Fact]
    public void A_stopped_database_is_named_once_and_comes_first()
    {
        _databaseUp = false;
        _profilerError = "refused";
        _search = MongotReadiness.NotServing;
        Record(MetricNames.MongotLagMs, Times(12, 60_000));
        _disk = new DiskUsage(100, 18);
        _setup = [new(SetupSteps.Connect, StepState.Failed), new(SetupSteps.Users, StepState.Failed)];
        var problems = Find();
        Assert.Equal(["The database is not answering", "The disk is nearly full"], problems.Select(p => p.Title));
        Assert.Equal([ProblemSeverity.Critical, ProblemSeverity.Warning], problems.Select(p => p.Severity));
        Assert.Contains("refused", problems[0].Detail);
        Assert.Equal("/setup", problems[0].Href);
    }

    [Theory]
    [InlineData(MongotReadiness.Unreachable, "The search engine is not answering", ProblemSeverity.Critical)]
    [InlineData(MongotReadiness.NotServing, "The search engine is not ready", ProblemSeverity.Warning)]
    public void A_search_engine_that_is_down_also_explains_its_setup_checks(MongotReadiness state, string title, ProblemSeverity severity)
    {
        _search = state;
        _setup = [new(SetupSteps.MongotReady, StepState.Failed), new(SetupSteps.SearchProbe, StepState.Failed)];
        var problem = Assert.Single(Find());
        Assert.Equal((title, severity, "/search-indexes"), (problem.Title, problem.Severity, problem.Href));
    }

    [Fact]
    public void A_full_disk_explains_a_search_engine_that_is_not_ready()
    {
        _disk = new DiskUsage(100, 12);
        _search = MongotReadiness.NotServing;
        Record(MetricNames.MongotLagMs, Times(12, 60_000));
        var problem = Assert.Single(Find());
        Assert.Equal(("The disk is too full for search", ProblemSeverity.Critical, "/#resources"), (problem.Title, problem.Severity, problem.Href));
        Assert.Contains("88% full", problem.Detail);
    }

    [Fact]
    public void Failed_setup_checks_are_named()
    {
        _setup = [new(SetupSteps.CacheSize, StepState.Failed), new(SetupSteps.Profiling, StepState.Failed)];
        var problem = Assert.Single(Find());
        Assert.Equal("2 setup checks fail", problem.Title);
        Assert.Contains(SetupSteps.CacheSize, problem.Detail);
        Assert.Contains(SetupSteps.Profiling, problem.Detail);
    }

    [Fact]
    public void Says_when_queries_cannot_be_checked()
    {
        _profilerError = "not authorized";
        var problem = Assert.Single(Find());
        Assert.Equal("Queries cannot be checked", problem.Title);
        Assert.Contains("not authorized", problem.Detail);
    }

    // WiredTiger holds a cache that is in use at about 80% full, so that alone is normal.
    [Theory]
    [InlineData(810, 0, false)]
    [InlineData(810, 3, false)]
    [InlineData(810, 4, true)]
    [InlineData(500, 50, false)]
    public void The_cache_is_too_small_when_a_whole_cache_of_data_is_read_back_in_five_minutes(long used, double readPerSecond, bool expected)
    {
        _cacheUsed = used;
        Record(MetricNames.MongodCacheReadBytesPerSecond, Times(40, readPerSecond));
        Assert.Equal(expected, Find().Any(p => p.Title == "The database cache is too small for the data in use"));
    }

    [Fact]
    public void A_short_dip_in_cache_use_does_not_hide_that_it_is_too_small()
    {
        Record(MetricNames.MongodCacheUsedBytes, 810);
        Record(MetricNames.MongodCacheReadBytesPerSecond, Times(20, 50));
        _cacheUsed = 550;
        Assert.Equal("The database cache is too small for the data in use", Assert.Single(Find()).Title);
    }

    // Six clients inserting flat out on a live server cost about 50 ms a second, which slowed nothing noticeably.
    [Fact]
    public void Operations_clearing_the_cache_replaces_the_cache_being_small()
    {
        _cacheUsed = 810;
        Record(MetricNames.MongodCacheStallMicrosPerSecond, Times(7, 50_000));
        Assert.Empty(Find());

        Record(MetricNames.MongodCacheReadBytesPerSecond, Times(40, 50));
        Record(MetricNames.MongodCacheStallMicrosPerSecond, Times(7, 400_000));
        var problem = Assert.Single(Find());
        Assert.Equal("Operations are held up clearing the database cache", problem.Title);
        Assert.Contains("400 ms", problem.Detail);
        Assert.Contains("DB_OVERSIGHT_CACHE_SIZE_MB", problem.Detail);
    }

    [Theory]
    [InlineData(MetricNames.MongodQueued, 3, "Operations are queuing")]
    [InlineData(MetricNames.MongotLagMs, 12_000, "Search is behind the database")]
    public void A_figure_must_stay_bad_for_a_minute(string series, double bad, string title)
    {
        Record(series, Times(6, bad));
        Assert.Empty(Find());

        Record(series, bad);
        Assert.Equal(title, Assert.Single(Find()).Title);

        Record(series, 0);
        Assert.Empty(Find());
    }

    [Fact]
    public void Old_readings_say_nothing_about_now()
    {
        Record(MetricNames.MongotLagMs, Times(10, 12_000));
        _clock.Advance(TimeSpan.FromMinutes(3));
        Assert.Empty(Find());
    }

    [Fact]
    public void Search_memory_is_short_only_when_collecting_garbage_does_not_free_any()
    {
        Record(MetricNames.MongotHeapUsedBytes, [.. Times(10, 950), 400, .. Times(10, 950)]);
        Assert.Empty(Find());

        Record(MetricNames.MongotHeapUsedBytes, Times(10, 950));
        var problem = Assert.Single(Find());
        Assert.Equal("The search engine is short of memory", problem.Title);
        Assert.Contains("MONGOT_JAVA_OPTIONS", problem.Detail);
    }

    [Fact]
    public void Shows_the_scan_that_reads_the_most_and_counts_the_others()
    {
        _log.Add(ProfileFixtures.Find("""{"a":1}""", docs: 500, returned: 0));
        _log.Add(ProfileFixtures.Find("""{"b":1}""", docs: 2000, returned: 10));
        _log.Add(ProfileFixtures.Find("""{"c":1}""", docs: 100, returned: 5));
        var problem = Assert.Single(Find());
        Assert.Equal("A query scans shop.orders without an index", problem.Title);
        Assert.Equal("""find {"b":"?"} read 2,000 documents to return 10 in 1 run. It leaves this list once it runs with an index. 2 other queries also scan a collection.""", problem.Detail);
        Assert.Equal("/index-advice", problem.Href);
    }

    [Fact]
    public void A_scan_goes_away_once_the_query_uses_an_index_or_stops_running()
    {
        var scan = ProfileFixtures.Find("""{"a":1}""");
        _log.Add(scan);
        Assert.Single(Find());

        _log.Add(scan with { PlanSummary = "IXSCAN { a: 1 }", Timestamp = scan.Timestamp.AddSeconds(5) });
        Assert.Empty(Find());

        _log.Add(scan with { Timestamp = scan.Timestamp.AddSeconds(9) });
        Assert.Single(Find());

        _clock.Advance(TimeSpan.FromMinutes(61));
        Assert.Empty(Find());
    }

    [Fact]
    public void A_scan_that_reads_little_more_than_it_returns_is_not_a_problem()
    {
        // Looking up one of five settings.
        _log.Add(ProfileFixtures.Find("""{"key":"theme"}""", docs: 5, returned: 1));
        Assert.Empty(Find());
    }

    [Fact]
    public void Reading_everything_on_purpose_is_not_a_problem()
    {
        _log.Add(ProfileFixtures.Find("{}"));
        Assert.Empty(Find());
    }

    [Theory]
    [InlineData("""[{"$match":{"status":"x"}},{"$count":"n"}]""", 1)]
    [InlineData("""[{"$match":{}},{"$count":"n"}]""", 0)]
    [InlineData("""[{"$group":{"_id":"$status"}}]""", 0)]
    public void Aggregations_count_when_they_start_with_a_filter(string pipeline, int expected)
    {
        _log.Add(ProfileFixtures.Aggregate(pipeline));
        Assert.Equal(expected, Find().Count);
    }
}
