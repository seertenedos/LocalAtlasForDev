using DbOversight.Core.Models;
using DbOversight.Core.Ports;
using MongoDB.Bson;

namespace DbOversight.Core.Setup;

/// <summary>
/// Checks every setup step and applies the runtime settings atlas-local cannot take as startup flags
/// (profiling, cache size). Safe to run repeatedly: each step checks before it changes anything.
/// A step whose prerequisite failed stays Pending and names what it waits for.
/// </summary>
public sealed class SetupSequence(
    IMongoAdmin mongo, IMongotClient mongot, ISearchProbe probe, SetupOptions options, TimeProvider clock)
{
    private const long Mb = 1024 * 1024;
    private static readonly HashSet<string> SystemDatabases = ["admin", "config", "local"];

    // Each step lists the steps that must be Done before it runs.
    private static readonly Dictionary<string, string[]> Prerequisites = new()
    {
        [SetupSteps.Connect] = [],
        [SetupSteps.ReplicaSet] = [SetupSteps.Connect],
        [SetupSteps.Users] = [SetupSteps.Connect],
        [SetupSteps.CacheSize] = [SetupSteps.Connect],
        [SetupSteps.Profiling] = [SetupSteps.Connect],
        [SetupSteps.MongotReady] = [],
        [SetupSteps.SearchProbe] = [SetupSteps.ReplicaSet, SetupSteps.MongotReady],
    };

    public async Task<SetupReport> RunAsync(IProgress<IReadOnlyList<SetupStepResult>>? progress, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var steps = SetupSteps.All.Select(n => new SetupStepResult(n, StepState.Pending)).ToArray();
        ServerVersions? versions = null;
        string? warning = null;

        for (var i = 0; i < steps.Length; i++)
        {
            var name = steps[i].Name;
            var blocker = Prerequisites[name].FirstOrDefault(p => steps.Single(s => s.Name == p).State != StepState.Done);
            if (blocker is not null)
            {
                steps[i] = steps[i] with { Detail = $"Waiting for \"{blocker}\"" };
                continue;
            }

            steps[i] = steps[i] with { State = StepState.Running };
            progress?.Report(steps.ToArray());
            steps[i] = await RunStepAsync(name, ct);

            if (name == SetupSteps.Connect && steps[i].State == StepState.Done)
            {
                versions = new ServerVersions(steps[i].Detail!, null);
                warning = Compatibility.CheckMongod(versions.Mongod);
            }
        }

        progress?.Report(steps.ToArray());
        return new SetupReport(steps, versions, warning, clock.GetUtcNow());
    }

    /// <summary>
    /// The cheap re-checks run on a timer after setup passed: that mongod and mongot still answer, profiling for
    /// new databases, and the cache size and profiling levels again in case mongod restarted (both are runtime
    /// settings and reset on restart).
    /// </summary>
    public async Task<IReadOnlyList<SetupStepResult>> SweepAsync(CancellationToken ct)
    {
        var results = new List<SetupStepResult> { await RunStepAsync(SetupSteps.Connect, ct) };
        if (results[0].State == StepState.Done)
        {
            results.Add(await RunStepAsync(SetupSteps.CacheSize, ct));
            results.Add(await RunStepAsync(SetupSteps.Profiling, ct));
        }
        else
        {
            // Their earlier results say nothing about a database that no longer answers.
            results.AddRange(SetupSteps.All
                .Where(n => n is not (SetupSteps.Connect or SetupSteps.MongotReady))
                .Select(n => new SetupStepResult(n, StepState.Pending, Detail: $"Waiting for \"{SetupSteps.Connect}\"")));
        }
        results.Add(await RunStepAsync(SetupSteps.MongotReady, ct));
        return results;
    }

    private async Task<SetupStepResult> RunStepAsync(string name, CancellationToken ct)
    {
        try
        {
            var (ok, text) = name switch
            {
                SetupSteps.Connect => await ConnectAsync(ct),
                SetupSteps.ReplicaSet => await ReplicaSetAsync(ct),
                SetupSteps.Users => await UsersAsync(ct),
                SetupSteps.CacheSize => await CacheSizeAsync(ct),
                SetupSteps.Profiling => await ProfilingAsync(ct),
                SetupSteps.MongotReady => await MongotReadyAsync(ct),
                SetupSteps.SearchProbe => await SearchProbeAsync(ct),
                _ => throw new ArgumentOutOfRangeException(nameof(name), name, null),
            };
            return ok ? new(name, StepState.Done, Detail: text) : new(name, StepState.Failed, Error: text);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception e)
        {
            return new(name, StepState.Failed, Error: Describe(e));
        }
    }

    private static string Describe(Exception e) => e switch
    {
        MongoAdminException { Failure: MongoAdminFailure.Unauthorized } =>
            $"{e.Message} Check DB_OVERSIGHT_ADMIN_USER and DB_OVERSIGHT_ADMIN_PASSWORD match the ones the database volume was created with.",
        MongoAdminException { Failure: MongoAdminFailure.Unreachable } =>
            $"{e.Message} mongod may still be starting.",
        _ => e.Message,
    };

    private async Task<(bool, string)> ConnectAsync(CancellationToken ct)
    {
        await mongo.PingAsync(ct);
        return (true, await mongo.GetMongodVersionAsync(ct));
    }

    private async Task<(bool, string)> ReplicaSetAsync(CancellationToken ct) =>
        await mongo.IsReplicaSetInitiatedAsync(ct)
            ? (true, "Initiated")
            : (false, "The replica set is not initiated. Search needs one; the atlas-local image initiates it on first start, so check the mongod logs.");

    private async Task<(bool, string)> UsersAsync(CancellationToken ct)
    {
        var existing = (await mongo.ListUsersAsync(ct)).ToHashSet(StringComparer.Ordinal);
        var missing = options.RequiredUsers.Where(u => !existing.Contains(u)).ToArray();
        return missing.Length == 0
            ? (true, string.Join(", ", options.RequiredUsers))
            : (false, $"Missing users: {string.Join(", ", missing)}. The atlas-local image creates them on first start of an empty volume.");
    }

    private async Task<(bool, string)> CacheSizeAsync(CancellationToken ct)
    {
        if (options.CacheSizeMb is not > 0)
        {
            return (true, "Left at mongod's default");
        }
        var target = options.CacheSizeMb.Value * Mb;
        var status = await mongo.GetServerStatusAsync(ct);
        var current = ReadLong(status, "wiredTiger", "cache", "maximum bytes configured");
        if (current != target)
        {
            await mongo.SetCacheSizeAsync(target, ct);
        }
        return (true, $"{options.CacheSizeMb} MB");
    }

    private async Task<(bool, string)> ProfilingAsync(CancellationToken ct)
    {
        var databases = (await mongo.ListDatabasesAsync(ct))
            .Where(d => !SystemDatabases.Contains(d) && d != options.ProbeDatabase && !IsInternal(d)).ToArray();
        if (databases.Length == 0)
        {
            return (true, "No databases yet. New ones are picked up automatically.");
        }

        var errors = new List<string>();
        foreach (var db in databases)
        {
            try
            {
                if ((await mongo.GetProfilingStatusAsync(db, ct)).Level == 2)
                {
                    continue;
                }
                // Level resets to 0 when mongod restarts, but the buffer survives: resize only when it is wrong,
                // since resizing drops the history in it. Resize first because it needs profiling off.
                var size = options.ProfileSizeMb * Mb;
                if (await mongo.GetProfileCollectionSizeAsync(db, ct) != size)
                {
                    await mongo.ResizeProfileCollectionAsync(db, size, ct);
                }
                await mongo.SetProfilingAsync(db, 2, null, ct);
            }
            catch (Exception e) when (e is not OperationCanceledException)
            {
                errors.Add($"{db}: {e.Message}");
            }
        }

        return errors.Count == 0
            ? (true, $"Level 2 on {databases.Length} {(databases.Length == 1 ? "database" : "databases")}")
            : (false, string.Join(Environment.NewLine, errors));
    }

    // mongot keeps its own metadata on mongod (for example __mdb_internal_search); names starting "__" are not user data.
    private static bool IsInternal(string database) => database.StartsWith("__", StringComparison.Ordinal);

    private async Task<(bool, string)> MongotReadyAsync(CancellationToken ct)
    {
        var readiness = await mongot.GetReadinessAsync(ct);
        return readiness switch
        {
            MongotReadiness.Ready => (true, "Serving"),
            MongotReadiness.Unreachable => (false, "mongot could not be reached on its health port. It may still be starting."),
            _ => (false, "mongot answered but is not ready." + await DiskHintAsync(ct)),
        };
    }

    // mongot pauses index builds near 85% disk used and says nothing but "Initial sync is paused" in its log.
    private async Task<string> DiskHintAsync(CancellationToken ct)
    {
        try
        {
            var stats = await mongo.GetDbStatsAsync("admin", ct);
            var used = ReadDouble(stats, "fsUsedSize");
            var total = ReadDouble(stats, "fsTotalSize");
            if (used is null || total is not > 0)
            {
                return " It may still be starting.";
            }
            var ratio = used.Value / total.Value;
            return ratio >= options.DiskWarningRatio
                ? $" The disk is {ratio * 100:0}% used; mongot stops building indexes at about {options.DiskWarningRatio * 100:0}%. Free some space."
                : " It may still be starting.";
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            return " It may still be starting.";
        }
    }

    private async Task<(bool, string)> SearchProbeAsync(CancellationToken ct)
    {
        try
        {
            var deadline = clock.GetUtcNow() + options.ProbeTimeout;

            // Creating the index goes through mongod to mongot over gRPC, which can refuse for a while after
            // /ready first reports serving (seen in CI), so creation is retried like the polls below.
            var prepared = await RetryUntilAsync(deadline, async () => { await probe.PrepareAsync(ct); return true; }, ct);
            if (!prepared.Ok)
            {
                return (false, $"Could not create the test search index.{prepared.LastError}");
            }

            var queryable = await RetryUntilAsync(deadline, async () => await probe.IsQueryableAsync(ct), ct);
            if (!queryable.Ok)
            {
                return (false, $"The test search index was not queryable after {options.ProbeTimeout.TotalSeconds:0} seconds.{queryable.LastError}");
            }

            // A queryable index can lag the insert by a moment, and mongot's first query stream can fail
            // ("gRPC stream establishment was cancelled", seen in CI), so retry until the deadline.
            var found = await RetryUntilAsync(deadline, async () => await probe.QueryAsync(ct) > 0, ct);
            return found.Ok
                ? (true, "Created, queried and dropped a test index")
                : (false, $"The test search index is queryable but $search returned no results.{found.LastError}");
        }
        finally
        {
            try
            {
                await probe.CleanupAsync(CancellationToken.None);
            }
            catch (Exception)
            {
                // Best effort: the next run's Prepare starts from whatever is left.
            }
        }
    }

    // Polls until the check passes or the deadline passes. Classified errors are retried; the last one is reported.
    private async Task<(bool Ok, string LastError)> RetryUntilAsync(DateTimeOffset deadline, Func<Task<bool>> check, CancellationToken ct)
    {
        var lastError = "";
        while (true)
        {
            try
            {
                if (await check())
                {
                    return (true, "");
                }
            }
            catch (MongoAdminException e)
            {
                lastError = $" Last error: {e.Message}";
            }
            if (clock.GetUtcNow() >= deadline)
            {
                return (false, lastError);
            }
            await Task.Delay(options.ProbePollInterval, clock, ct);
        }
    }

    private static long? ReadLong(BsonDocument doc, params string[] path) =>
        Read(doc, path) is { IsNumeric: true } v ? v.ToInt64() : null;

    private static double? ReadDouble(BsonDocument doc, params string[] path) =>
        Read(doc, path) is { IsNumeric: true } v ? v.ToDouble() : null;

    private static BsonValue? Read(BsonDocument doc, string[] path)
    {
        BsonValue current = doc;
        foreach (var key in path)
        {
            if (current is not BsonDocument d || !d.TryGetValue(key, out current))
            {
                return null;
            }
        }
        return current;
    }
}
