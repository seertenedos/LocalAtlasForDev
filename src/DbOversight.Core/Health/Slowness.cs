using System.Text.Json.Nodes;
using DbOversight.Core.Metrics;
using DbOversight.Core.Models;
using DbOversight.Core.Ports;
using DbOversight.Core.Queries;
using DbOversight.Core.Search;
using DbOversight.Core.Setup;

namespace DbOversight.Core.Health;

public enum ProblemSeverity { Warning, Critical }

/// <summary>One thing slowing the stack down now, what to do about it, and the page that shows more.</summary>
public sealed record Problem(ProblemSeverity Severity, string Title, string Detail, string Href, string LinkText);

/// <summary>The latest readings the "Why is it slow?" list is worked out from. Null parts have not been read yet.</summary>
/// <param name="ProfilerError">Set when the last read of the profiler failed.</param>
public sealed record SlownessReadings(
    DateTimeOffset Now,
    DatabaseHealth? Database,
    MetricsSnapshot? Search,
    long? SearchHeapMaxBytes,
    IReadOnlyList<SetupStepResult> Setup,
    SlowQueryReport Queries,
    string? ProfilerError,
    IMetricHistory History);

/// <summary>
/// Answers "Why is it slow?": every current problem in one list, the worst first. A problem that another one explains
/// is left out, so a stopped database is one line and not five.
/// </summary>
public static class Slowness
{
    /// <summary>A query that has not run for this long is no longer slowing anything down.</summary>
    public static readonly TimeSpan QueryWindow = TimeSpan.FromHours(1);

    /// <summary>mongot is normally within a few seconds of the database.</summary>
    public const double SearchLagMs = 10_000;

    /// <summary>
    /// How much of each second operations may spend clearing cache space. WiredTiger normally does it in the background
    /// and makes operations help when it falls behind, whether the cache is full of data or of changes not yet written.
    /// </summary>
    public const double CacheStallMicrosPerSecond = 200_000;

    /// <summary>The ratio Index advice uses. Below it, a scan reads little more than it returns.</summary>
    private const double WastefulRatio = Indexes.IndexAdviceReport.WastefulRatio;

    /// <summary>WiredTiger holds a cache in use at about 80%, so being this full is normal, and only means it has no room to spare.</summary>
    private const double CacheInFullUsePercent = 75;

    private const double HeapShortPercent = 90;
    private static readonly TimeSpan CacheReadWindow = TimeSpan.FromMinutes(5);
    private static readonly TimeSpan Briefly = TimeSpan.FromMinutes(1);
    private static readonly TimeSpan HeapWindow = TimeSpan.FromMinutes(3);

    public static IReadOnlyList<Problem> Find(SlownessReadings now)
    {
        ArgumentNullException.ThrowIfNull(now);
        var databaseDown = now.Database is { IsUp: false };
        var found = new List<Problem?>
        {
            databaseDown ? Critical("The database is not answering", now.Database!.Error ?? "", "/setup", "Setup checks") : null,
            SearchState(now.Search, databaseDown),
            Disk(now.Search?.Disk),
            FailedSetup(now, databaseDown),
        };
        if (now.Database?.Counters is { } counters)
        {
            found.Add(Cache(now, counters));
            found.Add(Queue(now));
        }
        if (now.Search is { Readiness: not MongotReadiness.Unreachable })
        {
            // Without the database, or with a full disk, search cannot keep up, and those lines say so.
            if (!databaseDown && now.Search.Disk?.Status != DiskStatus.Critical) found.Add(SearchLag(now));
            found.Add(SearchMemory(now));
        }
        if (!databaseDown)
        {
            found.Add(WorstScan(now));
            if (now.ProfilerError is { } error)
            {
                found.Add(Warning("Queries cannot be checked", $"The profiler could not be read: {error}", "/slow-queries", "Slow queries"));
            }
        }
        return found.OfType<Problem>().OrderByDescending(p => p.Severity).ToList();
    }

    private static Problem? SearchState(MetricsSnapshot? search, bool databaseDown) => search?.Readiness switch
    {
        MongotReadiness.Unreachable => Critical("The search engine is not answering",
            "Search queries fail until it is back. It usually restarts by itself after a crash.", "/search-indexes", "Search indexes"),
        // The disk or database line says why.
        MongotReadiness.NotServing when !databaseDown && search.Disk?.Status != DiskStatus.Critical => Warning("The search engine is not ready",
            "It may still be starting. If this stays, check the search engine's step on Setup.", "/search-indexes", "Search indexes"),
        _ => null,
    };

    private static Problem? Disk(DiskAssessmentResult? disk) => disk?.Status switch
    {
        DiskStatus.Critical => Critical("The disk is too full for search", disk.Message, "/#resources", "What uses the space"),
        DiskStatus.Warning => Warning("The disk is nearly full", disk.Message, "/#resources", "What uses the space"),
        _ => null,
    };

    private static Problem? FailedSetup(SlownessReadings now, bool databaseDown)
    {
        if (databaseDown) return null;
        var searchDown = now.Search is { Readiness: not MongotReadiness.Ready };
        var failed = now.Setup
            .Where(s => s.State == StepState.Failed && !(searchDown && s.Name is SetupSteps.MongotReady or SetupSteps.SearchProbe))
            .Select(s => s.Name).ToList();
        return failed.Count == 0 ? null : Warning(
            failed.Count == 1 ? "1 setup check fails" : $"{failed.Count} setup checks fail", $"{string.Join(", ", failed)}.", "/setup", "Setup checks");
    }

    private static Problem? Cache(SlownessReadings now, MongodCounters counters)
    {
        if (counters is not { CacheUsedBytes: { } used, CacheMaxBytes: { } max and > 0 }) return null;
        const string Advice = "Add indexes for the queries that scan, or raise DB_OVERSIGHT_CACHE_SIZE_MB.";
        if (Lasting(now, MetricNames.MongodCacheStallMicrosPerSecond, Briefly, v => v >= CacheStallMicrosPerSecond))
        {
            var stall = now.History.Query(MetricNames.MongodCacheStallMicrosPerSecond, now.Now - Briefly)[^1].Value;
            return Warning("Operations are held up clearing the database cache",
                $"Together they spend {stall / 1000:0} ms of every second making room in the {DisplayFormat.Bytes(max)} cache. Heavy writing or a cache that is too small causes this. {Advice}",
                "/#database-charts", "Cache chart");
        }
        // The highest use in the window, because it dips for a moment whenever changes are written out.
        var mostUsed = now.History.Query(MetricNames.MongodCacheUsedBytes, now.Now - CacheReadWindow).Select(p => p.Value).Append(used).Max();
        if (mostUsed < max * CacheInFullUsePercent / 100) return null;
        var read = Total(now.History.Query(MetricNames.MongodCacheReadBytesPerSecond, now.Now - CacheReadWindow));
        return read < max ? null : Warning("The database cache is too small for the data in use",
            $"It read {DisplayFormat.Bytes(read)} from disk in the last {CacheReadWindow.TotalMinutes:0} minutes, more than the {DisplayFormat.Bytes(max)} the cache can hold. A backup, an import or a new search index can cause this for a while. If it stays: {char.ToLowerInvariant(Advice[0])}{Advice[1..]}",
            "/#database-charts", "Cache chart");
    }

    private static Problem? Queue(SlownessReadings now) =>
        !Lasting(now, MetricNames.MongodQueued, Briefly, v => v > 0) ? null
        : Warning("Operations are queuing",
            "Some were waiting for a lock at every check in the last minute. A long write, an index build or a stuck transaction is the usual cause.",
            "/#database-charts", "Operations waiting chart");

    private static Problem? SearchLag(SlownessReadings now) =>
        !Lasting(now, MetricNames.MongotLagMs, Briefly, v => v >= SearchLagMs) ? null
        : Warning("Search is behind the database",
            $"An index is {DisplayFormat.Lag(now.History.Query(MetricNames.MongotLagMs, now.Now - Briefly)[^1].Value)} behind, so searches miss the newest changes. A large import is the usual cause.",
            "/search-indexes", "Lag of each index");

    /// <summary>The heap rises and falls as garbage is collected. It is short only when it never falls.</summary>
    private static Problem? SearchMemory(SlownessReadings now) =>
        now.SearchHeapMaxBytes is not (> 0 and var max)
        || !Lasting(now, MetricNames.MongotHeapUsedBytes, HeapWindow, v => v >= max * HeapShortPercent / 100) ? null
        : Warning("The search engine is short of memory",
            $"Its heap has stayed above {HeapShortPercent:0}% of {DisplayFormat.Bytes(max)} for {HeapWindow.TotalMinutes:0} minutes, which slows searches and indexing. Raise MONGOT_JAVA_OPTIONS.",
            "/#search-charts", "Heap chart");

    private static Problem? WorstScan(SlownessReadings now)
    {
        var scans = now.Queries.Queries
            .Where(q => q.LatestRunScanned && q.LastSeen >= now.Now - QueryWindow && q.ExaminedPerReturned >= WastefulRatio && HasFilter(q.Shape.Representative))
            .OrderByDescending(q => q.DocsExamined).ToList();
        if (scans.Count == 0) return null;
        var worst = scans[0];
        var others = scans.Count switch
        {
            1 => "",
            2 => " 1 other query also scans a collection.",
            var n => $" {n - 1} other queries also scan a collection.",
        };
        return Warning($"A query scans {worst.Shape.Database}.{worst.Shape.Collection} without an index",
            $"{worst.Shape.Summary} read {DisplayFormat.Count(worst.DocsExamined)} documents to return {DisplayFormat.Count(worst.Returned)} " +
            $"in {DisplayFormat.Count(worst.Executions)} {(worst.Executions == 1 ? "run" : "runs")}. It leaves this list once it runs with an index.{others}",
            "/index-advice", "Index advice");
    }

    /// <summary>Reading a whole collection on purpose, with no filter, is not something an index can improve.</summary>
    private static bool HasFilter(ProfiledOperation op) =>
        (op.Pipeline is { Count: > 0 } pipeline ? pipeline[0]?["$match"] as JsonObject : op.Filter) is { Count: > 0 };

    /// <summary>Every reading has been bad, up to the newest one, for at least this long.</summary>
    private static bool Lasting(SlownessReadings now, string series, TimeSpan duration, Func<double, bool> bad)
    {
        var points = now.History.Query(series, now.Now - 2 * duration);
        var run = points.Reverse().TakeWhile(p => bad(p.Value)).ToList();
        return run.Count > 0 && run[0].Timestamp - run[^1].Timestamp >= duration;
    }

    /// <summary>Turns per-second readings back into a total. Each reading covers the time since the one before it.</summary>
    private static double Total(IReadOnlyList<MetricPoint> perSecond) =>
        perSecond.Zip(perSecond.Skip(1), (a, b) => b.Value * (b.Timestamp - a.Timestamp).TotalSeconds).Sum();

    private static Problem Critical(string title, string detail, string href, string link) => new(ProblemSeverity.Critical, title, detail, href, link);
    private static Problem Warning(string title, string detail, string href, string link) => new(ProblemSeverity.Warning, title, detail, href, link);
}
