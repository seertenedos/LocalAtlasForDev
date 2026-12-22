using DbOversight.Core.Models;
using DbOversight.Core.Ports;
using DbOversight.Core.Setup;
using Microsoft.Extensions.Time.Testing;

namespace DbOversight.Core.Tests.Setup;

public class SetupSequenceTests
{
    private readonly FakeTimeProvider _clock = new(new DateTimeOffset(2026, 12, 21, 0, 0, 0, TimeSpan.Zero));
    private readonly FakeMongoAdmin _mongo = new();
    private readonly FakeMongot _mongot = new();
    private readonly FakeProbe _probe;
    private readonly SetupOptions _options = new() { ProbePollInterval = TimeSpan.Zero, ProbeTimeout = TimeSpan.FromSeconds(30) };

    public SetupSequenceTests() => _probe = new FakeProbe(_clock);

    private SetupSequence Sequence() => new(_mongo, _mongot, _probe, _options, _clock);

    private static SetupStepResult Step(SetupReport r, string name) => r.Steps.Single(s => s.Name == name);

    [Fact]
    public async Task Healthy_stack_completes_every_step_in_order()
    {
        var report = await Sequence().RunAsync(null, CancellationToken.None);

        Assert.Equal(SetupSteps.All, report.Steps.Select(s => s.Name));
        Assert.All(report.Steps, s => Assert.Equal(StepState.Done, s.State));
        Assert.True(report.AllDone);
        Assert.Equal("9.0.9", report.Versions?.Mongod);
        Assert.Null(report.CompatibilityWarning);
        Assert.Equal(_clock.GetUtcNow(), report.FinishedAt);
    }

    [Fact]
    public async Task Unreachable_mongod_fails_the_first_step_and_leaves_dependants_pending()
    {
        _mongo.PingError = new MongoAdminException(MongoAdminFailure.Unreachable, "connection refused");

        var report = await Sequence().RunAsync(null, CancellationToken.None);

        var connect = Step(report, SetupSteps.Connect);
        Assert.Equal(StepState.Failed, connect.State);
        Assert.Contains("connection refused", connect.Error);
        Assert.All(report.Steps.Where(s => s.Name is not SetupSteps.Connect and not SetupSteps.MongotReady),
            s => Assert.Equal(StepState.Pending, s.State));
        Assert.Contains(SetupSteps.Connect, Step(report, SetupSteps.Users).Detail);
        Assert.False(report.AllDone);
        Assert.Null(report.Versions);
    }

    [Fact]
    public async Task Wrong_credentials_say_so()
    {
        _mongo.PingError = new MongoAdminException(MongoAdminFailure.Unauthorized, "Authentication failed.");
        var connect = Step(await Sequence().RunAsync(null, CancellationToken.None), SetupSteps.Connect);
        Assert.Contains("Authentication failed.", connect.Error);
        Assert.Contains("DB_OVERSIGHT_ADMIN_PASSWORD", connect.Error);
    }

    [Fact]
    public async Task Mongot_steps_still_run_when_mongod_is_down()
    {
        _mongo.PingError = new MongoAdminException(MongoAdminFailure.Unreachable, "down");
        var report = await Sequence().RunAsync(null, CancellationToken.None);
        Assert.Equal(StepState.Done, Step(report, SetupSteps.MongotReady).State);
        Assert.Equal(StepState.Pending, Step(report, SetupSteps.SearchProbe).State);
    }

    [Fact]
    public async Task Uninitiated_replica_set_fails_its_step()
    {
        _mongo.ReplicaSetInitiated = false;
        var report = await Sequence().RunAsync(null, CancellationToken.None);
        Assert.Equal(StepState.Failed, Step(report, SetupSteps.ReplicaSet).State);
        Assert.Equal(StepState.Pending, Step(report, SetupSteps.SearchProbe).State);
    }

    [Fact]
    public async Task Missing_users_are_named()
    {
        _mongo.Users = ["admin"];
        var step = Step(await Sequence().RunAsync(null, CancellationToken.None), SetupSteps.Users);
        Assert.Equal(StepState.Failed, step.State);
        Assert.Contains("mongotUser", step.Error);
    }

    [Fact]
    public async Task Required_users_follow_the_configured_admin_name()
    {
        _options.AdminUser = "root";
        _mongo.Users = ["root", "mongotUser"];
        Assert.Equal(StepState.Done, Step(await Sequence().RunAsync(null, CancellationToken.None), SetupSteps.Users).State);
    }

    [Theory]
    [InlineData(MongotReadiness.NotServing, "not ready")]
    [InlineData(MongotReadiness.Unreachable, "could not be reached")]
    public async Task Mongot_not_ready_fails_and_blocks_the_probe(MongotReadiness readiness, string expected)
    {
        _mongot.Readiness = readiness;
        var report = await Sequence().RunAsync(null, CancellationToken.None);
        Assert.Equal(StepState.Failed, Step(report, SetupSteps.MongotReady).State);
        Assert.Contains(expected, Step(report, SetupSteps.MongotReady).Error);
        Assert.Equal(StepState.Pending, Step(report, SetupSteps.SearchProbe).State);
        Assert.False(_probe.Prepared);
    }

    [Fact]
    public async Task Mongot_not_ready_with_a_full_disk_points_at_the_disk()
    {
        _mongot.Readiness = MongotReadiness.NotServing;
        _mongo.FsUsed = 90;
        var error = Step(await Sequence().RunAsync(null, CancellationToken.None), SetupSteps.MongotReady).Error;
        Assert.Contains("90%", error);
        Assert.Contains("disk", error);
    }

    [Fact]
    public async Task Probe_waits_until_the_index_is_queryable_then_cleans_up()
    {
        _probe.QueryableAfterPolls = 3;
        _probe.HitsAfterQueries = 2;
        var step = Step(await Sequence().RunAsync(null, CancellationToken.None), SetupSteps.SearchProbe);
        Assert.Equal(StepState.Done, step.State);
        Assert.Equal(3, _probe.Polls);
        Assert.Equal(2, _probe.Queries);
        Assert.True(_probe.CleanedUp);
    }

    [Fact]
    public async Task Probe_that_never_becomes_queryable_times_out_and_still_cleans_up()
    {
        _probe.QueryableAfterPolls = int.MaxValue;
        var step = Step(await Sequence().RunAsync(null, CancellationToken.None), SetupSteps.SearchProbe);
        Assert.Equal(StepState.Failed, step.State);
        Assert.Contains("not queryable", step.Error);
        Assert.InRange(_probe.Polls, 29, 31);
        Assert.True(_probe.CleanedUp);
    }

    [Fact]
    public async Task Probe_that_never_finds_the_document_fails()
    {
        _probe.HitsAfterQueries = int.MaxValue;
        var step = Step(await Sequence().RunAsync(null, CancellationToken.None), SetupSteps.SearchProbe);
        Assert.Equal(StepState.Failed, step.State);
        Assert.Contains("no results", step.Error);
        Assert.True(_probe.CleanedUp);
    }

    [Fact]
    public async Task Probe_retries_transient_search_errors()
    {
        _probe.QueryErrors = 2;
        var step = Step(await Sequence().RunAsync(null, CancellationToken.None), SetupSteps.SearchProbe);
        Assert.Equal(StepState.Done, step.State);
    }

    [Fact]
    public async Task Probe_that_keeps_failing_reports_the_last_error()
    {
        _probe.QueryErrors = int.MaxValue;
        var step = Step(await Sequence().RunAsync(null, CancellationToken.None), SetupSteps.SearchProbe);
        Assert.Equal(StepState.Failed, step.State);
        Assert.Contains("gRPC stream establishment was cancelled", step.Error);
    }

    [Fact]
    public async Task Probe_retries_index_creation_while_mongot_warms_up()
    {
        _probe.PrepareErrors = 3;
        Assert.Equal(StepState.Done, Step(await Sequence().RunAsync(null, CancellationToken.None), SetupSteps.SearchProbe).State);
    }

    [Fact]
    public async Task Probe_error_is_reported_raw()
    {
        _probe.PrepareError = new MongoAdminException(MongoAdminFailure.CommandFailed, "Error connecting to Search Index Management service.");
        var step = Step(await Sequence().RunAsync(null, CancellationToken.None), SetupSteps.SearchProbe);
        Assert.Equal(StepState.Failed, step.State);
        Assert.Contains("Search Index Management", step.Error);
        Assert.True(_probe.CleanedUp);
    }

    [Fact]
    public async Task Cache_size_is_applied_when_it_differs()
    {
        _mongo.CacheBytes = 3L * 1024 * 1024 * 1024;
        var step = Step(await Sequence().RunAsync(null, CancellationToken.None), SetupSteps.CacheSize);
        Assert.Equal([512L * 1024 * 1024], _mongo.CacheSet);
        Assert.Equal(StepState.Done, step.State);
        Assert.Contains("512 MB", step.Detail);
    }

    [Fact]
    public async Task Cache_size_is_left_alone_when_already_right()
    {
        await Sequence().RunAsync(null, CancellationToken.None);
        Assert.Empty(_mongo.CacheSet);
    }

    [Theory]
    [InlineData(null)]
    [InlineData(0)]
    public async Task Cache_size_unset_leaves_the_default(int? mb)
    {
        _options.CacheSizeMb = mb;
        var step = Step(await Sequence().RunAsync(null, CancellationToken.None), SetupSteps.CacheSize);
        Assert.Empty(_mongo.CacheSet);
        Assert.Equal(StepState.Done, step.State);
        Assert.Contains("default", step.Detail);
    }

    [Fact]
    public async Task Cache_size_failure_is_reported()
    {
        _mongo.CacheBytes = 1;
        _mongo.CacheError = new MongoAdminException(MongoAdminFailure.CommandFailed, "bad config");
        var step = Step(await Sequence().RunAsync(null, CancellationToken.None), SetupSteps.CacheSize);
        Assert.Equal(StepState.Failed, step.State);
        Assert.Contains("bad config", step.Error);
    }

    [Fact]
    public async Task Profiling_is_turned_on_for_user_databases_only()
    {
        _mongo.Databases = ["admin", "config", "local", "db_oversight_setup", "__mdb_internal_search", "shop", "blog"];
        _mongo.Profiling["blog"] = new ProfilingStatus(2, 100);

        var step = Step(await Sequence().RunAsync(null, CancellationToken.None), SetupSteps.Profiling);

        Assert.Equal([("shop", 2)], _mongo.ProfilingSet);
        Assert.Equal([("shop", 16L * 1024 * 1024)], _mongo.Resized);
        Assert.Equal(StepState.Done, step.State);
        Assert.Contains("2 databases", step.Detail);
    }

    [Fact]
    public async Task Profiling_with_no_user_databases_says_so()
    {
        var step = Step(await Sequence().RunAsync(null, CancellationToken.None), SetupSteps.Profiling);
        Assert.Equal(StepState.Done, step.State);
        Assert.Contains("No databases yet", step.Detail);
    }

    [Fact]
    public async Task Profiling_failure_names_the_database_and_carries_on()
    {
        _mongo.Databases = ["a", "b"];
        _mongo.ProfilingErrors["a"] = new MongoAdminException(MongoAdminFailure.Unauthorized, "not authorized on a");
        var step = Step(await Sequence().RunAsync(null, CancellationToken.None), SetupSteps.Profiling);
        Assert.Equal(StepState.Failed, step.State);
        Assert.Contains("a: not authorized on a", step.Error);
        Assert.Equal([("b", 2)], _mongo.ProfilingSet);
    }

    [Fact]
    public async Task Profile_buffer_of_the_right_size_is_kept_when_level_was_reset()
    {
        _mongo.Databases = ["shop"];
        _mongo.ProfileSizes["shop"] = 16L * 1024 * 1024;
        await Sequence().RunAsync(null, CancellationToken.None);
        Assert.Empty(_mongo.Resized);
        Assert.Equal([("shop", 2)], _mongo.ProfilingSet);
    }

    [Fact]
    public async Task Sweep_picks_up_new_databases_and_reapplies_the_cache_size()
    {
        var seq = Sequence();
        await seq.RunAsync(null, CancellationToken.None);
        _mongo.Databases.Add("fresh");
        _mongo.CacheBytes = 1; // mongod restarted with its default

        var steps = await seq.SweepAsync(CancellationToken.None);

        Assert.Equal([SetupSteps.Connect, SetupSteps.CacheSize, SetupSteps.Profiling, SetupSteps.MongotReady], steps.Select(s => s.Name));
        Assert.All(steps, s => Assert.Equal(StepState.Done, s.State));
        Assert.Contains(("fresh", 2), _mongo.ProfilingSet);
        Assert.Equal([512L * 1024 * 1024], _mongo.CacheSet);
    }

    [Fact]
    public async Task Sweep_notices_when_mongot_stops_after_setup_passed()
    {
        _mongot.Readiness = MongotReadiness.Unreachable;

        var steps = await Sequence().SweepAsync(CancellationToken.None);

        Assert.Equal(StepState.Failed, steps.Single(s => s.Name == SetupSteps.MongotReady).State);
        Assert.Equal(StepState.Done, steps.Single(s => s.Name == SetupSteps.Connect).State);
    }

    [Fact]
    public async Task Sweep_marks_everything_that_needs_mongod_as_waiting_when_it_is_down()
    {
        _mongo.PingError = new MongoAdminException(MongoAdminFailure.Unreachable, "refused");

        var steps = await Sequence().SweepAsync(CancellationToken.None);

        Assert.Equal(SetupSteps.All.Order(), steps.Select(s => s.Name).Order());
        Assert.Equal(StepState.Failed, steps.Single(s => s.Name == SetupSteps.Connect).State);
        Assert.Equal(StepState.Done, steps.Single(s => s.Name == SetupSteps.MongotReady).State);
        Assert.All(steps.Where(s => s.Name is not (SetupSteps.Connect or SetupSteps.MongotReady)),
            s => Assert.Equal(StepState.Pending, s.State));
        Assert.Empty(_mongo.CacheSet);
    }

    [Fact]
    public async Task Old_mongod_gets_a_compatibility_warning()
    {
        _mongo.Version = "8.0.4";
        var report = await Sequence().RunAsync(null, CancellationToken.None);
        Assert.Contains("8.3", report.CompatibilityWarning);
    }

    [Fact]
    public async Task Progress_reports_each_step_as_it_runs()
    {
        var seen = new List<IReadOnlyList<SetupStepResult>>();
        await Sequence().RunAsync(new SyncProgress(seen.Add), CancellationToken.None);
        Assert.Contains(seen, snapshot => snapshot.Any(s => s.State == StepState.Running));
        Assert.All(seen.Last(), s => Assert.Equal(StepState.Done, s.State));
        Assert.All(seen.First(), s => Assert.NotEqual(StepState.Done, s.State));
    }

    [Fact]
    public async Task Cancellation_propagates()
    {
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Sequence().RunAsync(null, cts.Token));
    }

    [Fact]
    public async Task Unexpected_exceptions_are_reported_not_thrown()
    {
        _mongo.PingError = new InvalidOperationException("boom");
        var step = Step(await Sequence().RunAsync(null, CancellationToken.None), SetupSteps.Connect);
        Assert.Equal(StepState.Failed, step.State);
        Assert.Contains("boom", step.Error);
    }

    private sealed class SyncProgress(Action<IReadOnlyList<SetupStepResult>> report) : IProgress<IReadOnlyList<SetupStepResult>>
    {
        public void Report(IReadOnlyList<SetupStepResult> value) => report(value);
    }
}
